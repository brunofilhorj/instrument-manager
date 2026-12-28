# InstrumentManager.Messaging

Infraestrutura Kafka compartilhada pelos hosts: produtor com chave e cabeçalhos, consumidor como `BackgroundService`, retentativa com backoff e DLQ. O desenho está nas decisões 6 e 7 do [design da Fase 1](../../.kiro/specs/fase-1-confianca/design.md) e nas convenções de [`docs/spec/09-eventos.md`](../../docs/spec/09-eventos.md).

## Quando usar

Sempre que um host publica ou consome um tópico `im.*`. O host registra o que precisa e implementa só o `IEventHandler<T>`.

## Quando não usar

Não ponha regra de negócio aqui nem no handler além de orquestrar: a regra fica no Domain e no host. A biblioteca não deduplica: o handler deduplica por `EventId`.

## Componentes

| Tipo | Papel |
| --- | --- |
| `IEventProducer<T>` / `KafkaEventProducer<T>` | Publica o `EventEnvelope<T>` com a chave de partição e os cabeçalhos `EventId`, `Type`, `SchemaVersion`, `CorrelationId` e o contexto de trace W3C. |
| `IEventSerializer<T>` | Envelope ↔ bytes. Com `KafkaOptions.SchemaRegistryUrl`, `AvroEventSerializer<T>` (formato no fio do Confluent); sem ela, `JsonEventSerializer<T>`. |
| `TopicSchemaRegistration` | Registra o schema do tópico no subject `<tópico>-value` com compatibilidade `BACKWARD`, no primeiro uso. |
| `KafkaConsumerHost<T>` | Consome um tópico, chama o handler e confirma o offset só depois do processamento (ao menos uma vez). |
| `DeadLetterReplayer` | Republica no tópico original o que está na `.dlq` e ainda não voltou, sem os cabeçalhos `dlq-*`. O grupo `im.dlq-replay` marca até onde já foi. |
| `DeadLetterBacklog` / `DeadLetterMonitor` | Mede o que espera replay em cada DLQ e publica `im.dlq.pending` e `im.dlq.oldest_age` (segundos), por tópico. |
| `MessagingTracing` / `MessagingMetrics` | Span de publicação (Producer) e de consumo (Consumer, filho do `traceparent` do cabeçalho), com `im.correlation_id`; contadores `im.messaging.published`, `im.messaging.consumed` e `im.messaging.dead_lettered` por tópico. |
| `BrokerlessClientWatchdog` | Devolve o endereço inicial ao consumidor ou produtor do host que passou 30 s sem conhecer nenhum broker, registra um aviso e soma em `im.messaging.brokers_restored`, por cliente. |
| `DeadLetterPublisher` | Desvia para `<tópico>.dlq` com chave, valor e cabeçalhos originais, mais `dlq-reason`, `dlq-topic`, `dlq-partition` e `dlq-offset`. |

Um host pode registrar vários consumidores, inclusive com o mesmo `T` (o `im.dq.v1` e o `im.admin.v1` usam `object`). Cada `AddKafkaConsumer<T, THandler>` lê o próprio tópico com o próprio `THandler`.

Falha do handler é retentada com backoff exponencial e jitter (`KafkaConsumerOptions.MaxRetryAttempts` e `RetryDelay`). Esgotadas as tentativas, a mensagem vai para a DLQ e o offset é confirmado, para que uma mensagem envenenada não trave a partição. Mensagem que nem desserializa vai direto para a DLQ. Erro não fatal do broker (tópico ainda não criado, por exemplo) não derruba o consumidor.

### Cliente que esquece os brokers

O librdkafka 2.16.0 tem um defeito aberto ([issue 5301](https://github.com/confluentinc/librdkafka/issues/5301)): um broker que está desligando, ou isolado pelo controller, pode responder que o cluster não tem brokers. O cliente esquece todos e, numa corrida, cancela a própria reconexão. Ele para para sempre, sem erro nem log, com o host de pé. O `BrokerlessClientWatchdog` contorna isso pelas estatísticas do cliente, sem recriá-lo.

- Não troque `metadata.recovery.strategy` para `none`: o cliente passa a travar sempre, não só na corrida.
- Voltar para uma versão anterior também não resolve: na 2.11.1 o cliente para na queda e só volta minutos depois.
- Remova o vigia quando o `Confluent.Kafka` trouxer um librdkafka com a issue corrigida.

```csharp
builder.Services
    .AddKafkaMessaging(new KafkaOptions
    {
        BootstrapServers = "localhost:9092",
        SchemaRegistryUrl = "http://localhost:8081",
    })
    .AddKafkaConsumer<InstrumentCandidate, CandidateHandler>(new KafkaConsumerOptions
    {
        Topic = Topics.InstrumentCandidate,
        GroupId = "master",
    });
```

Os testes ficam em `tests/InstrumentManager.Integration.Tests/Messaging`, com Kafka e Schema Registry em Testcontainers: entrega, retentativa, reentrega depois de queda sem commit, desvio para a DLQ, recuperação de cliente sem broker e round-trip Avro de todos os eventos.

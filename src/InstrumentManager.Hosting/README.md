# InstrumentManager.Hosting

O que a `api` e o `worker` precisam para rodar vários módulos no mesmo processo.

- **`AddSharedSettings`:** copia `ConnectionStrings:InstrumentManager` e a seção `Shared` para a seção de cada módulo. `Shared:Kafka:BootstrapServers` vira `Landing:Kafka:BootstrapServers`, `Master:Kafka:BootstrapServers` e assim por diante. O valor de `Shared` vence o do módulo, porque no processo há um cliente Kafka, um cliente do Registry e um destino de payload só. Valor vazio é ignorado. Sem a connection string, a aplicação não sobe.
- **`AddInstrumentManagerHealth` e `MapInstrumentManagerHealth`:** `/health` consulta o banco e `/health/live` só responde.

## Quando não usar

Um módulo que roda sozinho lê a própria seção e não precisa do `Shared`.

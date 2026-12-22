# Design — Fase 2.0 (base única antes da produção)

## Decisões

### Avro

1. **Um arquivo por evento.** `dq.conflict-detected` (v1 a v3) e `dq.resolved` (v1 e v2) são consolidados em `v1.avsc`. Os demais já têm só a `v1`.
2. **`category` obrigatória** nos dois eventos e nos records. Saem o padrão do construtor de `DqConflictDetected` e os `?? DqCategory.Field` de `CandidateApplier`, `IssueStore` e `IdentityStore`. `criticality`, `instrumentKind`, `instrumentName` e os campos de decisão continuam opcionais, porque há caso real sem eles. O `mode` do claim em `instrument.candidate` perde o padrão `Active` no schema: os produtores sempre o informam.
3. **O mecanismo de versões fica.** `SchemaFiles`, `SchemaVersion` no envelope e `SchemaCompatibilityTests` continuam, porque serão usados no congelamento. Sai só o teste do campo `mode` sobre candidates antigos. Entra um teste que exige uma versão por evento, removido no congelamento.
4. **O registry continua `BACKWARD`.** Mudança compatível se registra sozinha no ambiente local. Mudança incompatível é recusada na primeira publicação do tópico; `TopicSchemaRegistration` troca o erro do registry por um que cita o subject e a limpeza. Desligar a verificação deixaria mensagens ilegíveis no tópico, e o erro só apareceria no consumidor.

### Banco

5. **Uma `V001` por diário.** Landing (3 migrações hoje), identidade (5), Normalizer (2), Master (9), Admin (3) e Quality (3). Colunas e restrições acrescentadas depois entram no `CREATE TABLE`. A `MasterMigrationV003` some: a `V001` de identidade já lista todos os status. Os seis diários continuam separados, como no ADR "Cada host migra o próprio schema".
6. **Executor único.** O código de aplicar migração está copiado em seis classes, e o checksum entraria nas seis. Ele vai para uma biblioteca pequena, `InstrumentManager.Persistence` (só Npgsql), com `SchemaRunner` e `SchemaMigration(Version, Name, Sql)`. Cada host declara o diário e a lista. O bloqueio por `pg_advisory_xact_lock` passa a valer para todos. O executor aceita várias versões, para o congelamento.
7. **Checksum.** SHA-256 do SQL, com fim de linha normalizado, em `checksum text NOT NULL` no diário. Como a `V001` gera listas a partir de enums, um valor novo de enum também é detectado; hoje a restrição ficaria desatualizada sem aviso.
8. **Banco divergente.** Checksum diferente, diário sem a coluna ou versão acima da conhecida lançam `SchemaDriftException`, com o diário, e nada é alterado. O host nunca apaga dado: a limpeza é decisão de quem desenvolve. No compose, os hosts .NET sobem com `init: true`: como PID 1, o `dotnet` não encerra depois de uma falha na subida e fica preso a 100% de CPU, com o contêiner aparentemente no ar.
9. **Master espera os donos.** O `OwnerSchema` compara versão e checksum. Diário ausente ou atrasado, espera; diário divergente, falha na hora, em vez de esperar para sempre.
10. **Colunas nulas para linhas antigas** (`claim.batch_id`, `raw_batches.cadastral_hash`, `cadastral_change`) continuam nulas nesta fase. Apertar a restrição é mudança de comportamento e exige olhar cada escrita.

### Limpeza

11. **Comando:** `docker compose down -v && docker compose up -d --build`. Apaga banco, tópicos, schemas registrados, payloads brutos, métricas e o que foi feito pela Admin.Web (curadoria e configuração do Registry). Os arquivos em `data/inbox/` ficam no disco e entram de novo na subida. Limpar só o banco ou só o Kafka não serve: os dois guardam estado um do outro.

## Testes

- **Contracts:** uma versão por evento e round-trip.
- **Integration:** `SchemaRunner` nos quatro casos do critério 2.4, concorrência, e o Master diante de dono ausente e de dono divergente.
- **Equivalência (uma vez, na T-04):** schema gerado antes e depois, comparado por `information_schema`, `pg_constraint`, `pg_indexes`, funções e triggers. O resultado vai no resumo da task; o comparador não fica no repositório.

## Riscos

- **Perder uma restrição ou índice na consolidação.** É o que a comparação de equivalência cobre.
- **Curadoria e configuração locais somem na limpeza.** Aceito enquanto for só desenvolvimento.
- **Esquecer de congelar.** O congelamento está nos critérios de saída da Fase 3 no roadmap.

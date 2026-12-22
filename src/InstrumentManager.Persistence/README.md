# InstrumentManager.Persistence

Executor das migrações dos hosts com banco (Landing, Normalizer, Master, Admin.Api e Quality).

- `SchemaRunner`: aplica as migrações de um diário em ordem, numa transação, com `pg_advisory_xact_lock` no nome do diário. Cada host declara o diário e a lista no seu `*Schema`.
- `SchemaMigration`: versão, nome e SQL. O checksum vem do SQL e fica gravado no diário.
- `SchemaDriftException`: o banco foi criado por outro SQL. O host não sobe e nada é alterado.

Antes da produção, a tabela muda na própria migração do diário (ver "Antes da produção" no [`AGENTS.md`](../../AGENTS.md)). Quem já tem o banco criado recebe o `SchemaDriftException` e precisa zerar os volumes. Qualquer mudança no SQL conta, inclusive um comentário ou um valor novo num enum usado em `CHECK`.

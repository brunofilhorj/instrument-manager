# Tasks — Fase 2.0 (base única antes da produção)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Pré-requisito:** Fase 1 concluída.

**Como executar:** `./scripts/task.sh fase-2.0-base-pre-producao T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

A orientação no `AGENTS.md` e em `docs/spec/` já foi incluída junto com esta spec.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Contratos | T-01 |
| 2 | Banco | T-02 → T-04 |
| 3 | Fechamento | T-05 |

---

## Grupo 1 — Contratos

- [ ] T-01 — Avro com uma versão por evento

**Objetivo:** Consolidar os schemas na `v1`.

**Entradas:** `requirements.md` §1; `design.md` (decisões 1 a 4); `Contracts/Schemas/dq.*`; `TopicSchemaRegistration`

**Passos:**
1. Levar os campos da última versão para a `v1.avsc` de `dq.conflict-detected` e `dq.resolved`; apagar `v2` e `v3`.
2. `category` obrigatória nos schemas e nos records; remover os valores presumidos.
3. Teste de uma versão por evento; ajustar os que esperam a versão 3 e remover o do campo `mode`.
4. Mensagem clara quando o registry recusa o schema, com teste de integração.
5. README do Contracts: evolução antes e depois do congelamento.

**Saída:** Critérios 1.4 verdes.

---

## Grupo 2 — Banco

- [ ] T-02 — Executor único com checksum

**Objetivo:** Detectar banco criado por outra `V001`.

**Entradas:** `requirements.md` §2; `design.md` (decisões 6 a 9); `*Schema.cs` e `SchemaMigrationLock` dos hosts; `OwnerSchema`

**Passos:**
1. `InstrumentManager.Persistence` com `SchemaRunner`, `SchemaMigration` e `SchemaDriftException`, na solução (e no build das imagens, se ele listar projetos).
2. Trocar as seis cópias pelo executor, ainda com as migrações de hoje; remover os `SchemaMigrationLock`.
3. `OwnerSchema`: esperar dono atrasado e falhar com dono divergente.
4. Testes: banco vazio, subida repetida, concorrência, SQL alterado e diário da Fase 1 sem checksum.

**Saída:** Suíte de integração verde, com as migrações atuais.

---

- [ ] T-03 — Uma migração para Landing, identidade e Normalizer

**Objetivo:** Consolidar os donos que o Master espera.

**Entradas:** T-02; `design.md` (decisões 5 e 10); `Landing/Persistence`; `Normalizer/Persistence`

**Passos:**
1. Antes de editar, guardar no scratchpad o schema completo gerado pelas migrações atuais dos seis diários.
2. Consolidar as três `V001` e apagar as demais.
3. Comparar as tabelas desses diários com o schema guardado.

**Saída:** Sem diferença além da ordem das colunas; testes verdes.

---

- [ ] T-04 — Uma migração para Master, Admin e Quality

**Objetivo:** Concluir a consolidação.

**Entradas:** T-03; `design.md` (decisões 5 e 10); `Persistence` dos três hosts

**Passos:**
1. Consolidar as três `V001`, sem a troca de restrição da `MasterMigrationV003`.
2. Comparar o schema completo dos seis diários com o guardado na T-03 (se ele não existir mais, gerar de novo a partir do último commit anterior à T-03).
3. Teste que exige uma migração por diário, removido no congelamento.

**Saída:** Schema equivalente; critérios 2.4 verdes.

---

## Grupo 3 — Fechamento

- [ ] T-05 — Compose, roteiro e critérios de saída

**Objetivo:** Provar a base nova de ponta a ponta.

**Entradas:** `requirements.md` §3 e §4; `design.md` (decisão 11); README

**Passos:**
1. README: seção curta "Mudou contrato ou tabela", com o comando e o que ele apaga. Ajustar os READMEs de Master e Normalizer.
2. No compose, subir com os volumes da Fase 1 e conferir a mensagem. **Pedir confirmação antes de zerar os volumes.**
3. Zerar, subir e executar o roteiro.
4. Conferir se `AGENTS.md` e `docs/spec/` descrevem o que foi implementado; roadmap.

**Saída:** Suíte completa verde; roteiro executado do zero.

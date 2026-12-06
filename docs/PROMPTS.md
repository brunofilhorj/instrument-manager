# Prompts para começar

Use um prompt por vez e revise o resultado antes do próximo. Peça sempre que o agente pergunte quando algo estiver ambíguo.

## Kiro (spec primeiro)

1. Spec da Fase 0:

```
Crie uma spec para a Fase 0 do Instrument Manager. Contexto: #[[file:AGENTS.md]], #[[file:docs/spec/02-modelo.md]], #[[file:docs/spec/03-identidade.md]], #[[file:docs/spec/04-survivorship.md]], #[[file:docs/spec/07-fonte-inoa.md]].
Escopo: ações, units, BDRs, FIIs, ETFs e CDB, com o Inoa como fonte. Gere requirements.md (critérios de aceite), design.md e tasks.md na ordem sugerida em AGENTS.md. Use os arquivos de samples/ como casos de teste. Não implemente ainda.
```

2. Depois de revisar a spec, execute as tarefas uma a uma (prompt abaixo).

## Executar uma task (qualquer agente)

Prompt mínimo — uma conversa por task, para manter o contexto curto:

```
Execute a task T-06 da spec fase-0-inoa.
```

O agente deve seguir o `AGENTS.md`: `./scripts/task.sh fase-0-inoa T-06`, ler só as Entradas, implementar, marcar `- [x]`, sugerir commit sem commitá-lo até você pedir.

Chore ou correção sem task:

```
Chore: corrija X em Y. Sem task de spec.
```

## Cursor, Antigravity e Claude Code (primeira feature sem citar ID)

As regras já são carregadas pelos arquivos do repositório. Se preferir começar sem o ID:

```
Leia AGENTS.md. Qual a próxima task aberta em fase-0-inoa? Confirme comigo antes de executar.
```

Ou aponte a task direto (preferível):

```
Execute fase-0-inoa T-01.
```

## Dicas

- Anexe só os arquivos de `docs/spec/` (ou seções) das **Entradas** da task, não todos.
- Quando uma decisão de desenho mudar, atualize o arquivo de `docs/spec/` na mesma tarefa.
- Peça ao agente que liste as suposições antes de codar.
- Não force task/ADR para chore simples.

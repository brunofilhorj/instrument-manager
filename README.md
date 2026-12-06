# Instrument Manager: pacote de documentação para agentes de código

Conteúdo:

```
AGENTS.md                 contexto e regras para qualquer agente
CLAUDE.md                 importa o AGENTS.md (Claude Code)
.cursor/rules/*.mdc       regras do Cursor
.agents/rules/*.md        regras do Antigravity
.kiro/steering/*.md       steering do Kiro
.kiro/specs/<spec>/       requirements, design, tasks (implementação)
scripts/task.sh           extrai um bloco de task: ./scripts/task.sh <spec> <ID>
docs/                     especificação técnica, diagramas e prompts
samples/                  payloads reais do Inoa e da Nelogica (e-mails anonimizados)
```

## Como usar

1. Copie o conteúdo deste pacote para a raiz do repositório.
2. Abra o repositório na ferramenta e comece por `docs/PROMPTS.md`.
3. Features planejadas: uma task por vez (`./scripts/task.sh fase-0-inoa T-01`). Chore simples não precisa de task.

| Ferramenta | O que ela lê |
| --- | --- |
| Kiro | `AGENTS.md` na raiz e `.kiro/steering/`. As specs ficam em `.kiro/specs/` e o Kiro as gera pelo prompt de `docs/PROMPTS.md`. |
| Cursor | `AGENTS.md` e `.cursor/rules/*.mdc` |
| Antigravity | `AGENTS.md` ou `GEMINI.md` na raiz e `.agents/rules/*.md` |
| Claude Code | `CLAUDE.md`, que importa o `AGENTS.md` |

As convenções de cada ferramenta mudam com o tempo. Se algo não for carregado, confira a documentação da versão que você usa.

## Atualização

A fonte de verdade é `docs/spec/`. Quando uma decisão mudar, atualize o arquivo correspondente e o `AGENTS.md`, se afetar um princípio. O HLD (para o time e o negócio) deve ser exportado do documento e colocado em `docs/hld/`.

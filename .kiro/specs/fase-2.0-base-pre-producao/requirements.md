# Fase 2.0 — Base única antes da produção

## Visão geral

- **O quê:** voltar os contratos Avro e o schema do banco a uma versão só, a `v1`, e editá-la no lugar enquanto não houver produção.
- **Por quê:** a aplicação não tem dado a preservar nem consumidor externo. Versionar cada mudança só acumula arquivo: hoje são 25 migrações para 6 diários e três schemas Avro excedentes, e a Fase 2 somaria outros.
- **Pré-requisito:** Fase 1 concluída (`.kiro/specs/fase-1-confianca`).
- **Depois dela:** a 2.1 (`fase-2.1-esteira-enriquecimento`).
- **Fora do escopo:** mudar comportamento, evento ou tabela além da consolidação; versões do Registry (são configuração auditada, não schema); nome dos tópicos (`im.*.v1` fica).

## Regra e validade

- **Vale até o fim da Fase 3**, quando o enriquecimento termina, ou antes, no primeiro ambiente com dado a preservar ou no primeiro consumidor externo.
- **Enquanto vale:** contrato e tabela mudam na própria `v1`. Quem faz a mudança avisa que é preciso zerar os volumes.
- **Quando acaba:** a `v1` do momento é congelada. Daí em diante valem versão nova, compatibilidade backward e expand/contract.

## Requisitos

### 1. Contratos Avro

1.1. Cada evento tem um só arquivo, `v1.avsc`, com todos os campos de hoje.

1.2. Campo que só era opcional por causa da versão anterior passa a obrigatório. Campo que pode mesmo faltar continua opcional.

1.3. Schema incompatível com o do registry local falha com mensagem que indica zerar os volumes, e o evento continua na outbox.

1.4. **Critérios de aceite:** round-trip de todos os eventos; um teste falha se aparecer um `v2.avsc` antes do congelamento.

### 2. Schema do banco

2.1. Cada diário tem uma só migração, `V001`, que cria as tabelas na forma final.

2.2. O schema criado é equivalente ao de hoje: mesmas tabelas, colunas, tipos, padrões, restrições, índices, funções e triggers. A ordem das colunas pode mudar.

2.3. O diário guarda o checksum da migração aplicada. Banco criado por uma `V001` diferente, ou pelas migrações da Fase 1, impede a subida do host com mensagem que indica zerar os volumes.

2.4. **Critérios de aceite:**
- Banco vazio: todos os hosts sobem e a suíte passa.
- Banco da Fase 1: o host não sobe, e a mensagem diz o que fazer.
- `V001` editada depois de aplicada: idem.
- Subida repetida, sem mudança: nada é aplicado.

### 3. Orientação

3.1. `AGENTS.md`, `docs/spec/` e READMEs descrevem a mesma regra, a validade e o comando de limpeza.

### 4. Critérios de saída

- Compose zerado sobe e o roteiro do README roda do zero.
- Suíte completa verde.

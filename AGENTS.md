# Instrument Manager

Base consolidada e enriquecida de instrumentos financeiros (renda variável, renda fixa e fundos), alimentada por várias fontes plugáveis. Uso interno, com a porta aberta para parceiros no futuro. A documentação completa está em `docs/spec/` (índice em `docs/README.md`). Specs de implementação ficam em `.kiro/specs/<spec>/`.

## Execução de trabalho

Trabalho de feature planejada passa por uma task em `.kiro/specs/<spec>/tasks.md`. Chore, correção pontual ou ajuste simples **não** exigem task nem branch amarrada a ID — não invente task nem infle `docs/` só para formalizar.

- Se o prompt trouxer **spec + ID** (ex.: `fase-0-inoa` `T-06`): execute só essa task.
- Se faltar spec ou ID e o pedido parecer feature de uma spec: **pergunte** qual spec/ID usar. Não assuma.
- Se o usuário disser que é chore / sem task, ou for claramente pontual: siga sem abrir `tasks.md` e sem criar documentação extra.

Quando for uma task de spec:

1. Extraia o bloco com `./scripts/task.sh <spec> <ID>`. **Não** abra o `tasks.md` inteiro.
2. Leia só as **Entradas** da task (grepe seções; não carregue a spec toda). Use `docs/spec/` citados e, se preciso, o código já existente em vez de reler tasks anteriores.
3. Uma task por vez. Se depender de outra ainda `- [ ]`, avise e pare.
4. Durante a task, rode só os testes do projeto afetado (`dotnet test tests/<Projeto>` ou com `--filter`). Rode a suíte completa, incluindo `InstrumentManager.Integration.Tests`, uma única vez antes de marcar a task como concluída.
5. Ao concluir, marque `- [x]` no `tasks.md` da spec.
6. Não faça commit, push ou PR a menos que o usuário peça. Commits pequenos; com ID da task na mensagem quando houver task.

## Antes de implementar

1. Leia o arquivo de `docs/spec/` (e as Entradas da task, se houver) relacionado ao trabalho. Eles são a fonte de verdade do desenho.
2. Antes de gerar ou alterar código, leia `coding-standards.md`. Em conflito com este arquivo ou com `docs/spec/`, prevalecem este arquivo e a spec. A seção 3 daquele documento (projeto novo) não se aplica: a estrutura deste repositório já está definida abaixo.
3. Não invente campos, tipos de identificador nem regras. Se algo estiver ambíguo ou faltando, pergunte e registre a decisão em `docs/spec/` **quando a mudança for de desenho** — não abra ADR/spec por chore cosmético.
4. Use os payloads de `samples/` como fixtures de teste. Eles são amostras reais (com e-mails anonimizados).

## Stack

.NET 10 e C# (nullable habilitado), ASP.NET Core, PostgreSQL (Aurora), Kafka (MSK), Redis (ElastiCache), OpenSearch, S3. Interfaces em React com TypeScript. Testes com xUnit. Infraestrutura na AWS.

## Princípios que não se negociam

- **Claims e registro consolidado.** Cada fonte grava claims (campo, valor, fonte, quando observou). O valor consolidado é derivado pela survivorship e pode ser recalculado.
- **Identidade por aliases.** `instrument_id` é um UUID v7 nosso. Qualquer código externo resolve pela tabela `Instrument_Aliases`. Instrumento = linha negociável (cada ticker). O ISIN identifica o papel (Security) e pode ser compartilhado (ENBR3 e ENBR3F). Só fonte de cadastro cria instrumento; fontes de preço e de faceta deixam referência pendente.
- **Hold em vez de valor duvidoso.** Divergência ou falha de validação em campo crítico mantém o valor atual (Held). Instrumento novo com conflito crítico fica Pending e não é publicado. Termos de renda fixa são imutáveis após a emissão.
- **Anticorrupção na entrada.** Um adaptador por transporte e um mapeador por formato. O núcleo nunca vê o formato do fornecedor.
- **Dois relógios.** Cada valor guarda quando vale no mercado (`ValidFrom/To`) e quando o sistema soube (`RecordedAt`).
- **Eventos e leitura separada.** Mudanças saem por outbox para o Kafka. A Query API usa modelo de leitura próprio.
- **Preço como observações.** Uma observação por fonte e base (Market ou Model), validada, com seleção por política e detecção de divergência. O cálculo de curva fica no Pricing externo.
- **Configuração no Registry.** Escopo por fonte (alvos e modo Active, Shadow ou Off), prioridades, tolerâncias, campos críticos, SLA e retenção são configuração versionada e auditada.
- **Enriquecimento por claim ou por faceta.** Dado que descreve o instrumento e concorre com o Inoa entra como claim. Dado com dono, ciclo de vida ou série própria (preço, pricing, produtos relacionados, análises) é faceta: entra por referência e por evento, é registrado no Registry e sai com `include=`. O Instrument Manager nunca chama os sistemas de origem.

## Fontes

- **Inoa:** fonte única de cadastro de todas as classes.
- **Nelogica:** market data (preço). O mapeamento de cadastro existe, mas fica desligado por padrão.
- **Pricing externo e sistemas de produtos relacionados** (operações estruturadas, termo): fontes de faceta, por Kafka ou outro transporte, pelo contrato genérico de produto relacionado.
- **B3, arquivos públicos de empréstimo de ativos (BTC):** produto relacionado `SecuritiesLending`. Arquivo baixado à mão para a pasta de entrada; não automatize o download (a B3 veda a coleta automatizada).

## Regras de código

- Mapeadores e o engine de survivorship são funções puras, sem I/O, com testes.
- Datas de calendário são `DateOnly`, sem conversão de fuso. Dinheiro e taxas são `decimal`.
- Sentinelas (`0`, `Unset`, `2999-12-31`, `9999-12-31`, `1753-01-01`) significam desconhecido. Use `hasIssueDate` e `hasMaturityDate` do Inoa.
- Normalize identificadores por tipo (CNPJ com 14 dígitos, caixa e espaços).
- Não mapeie dados pessoais (`author`, `lastEditor`). Não armazene e-mails.
- Campos que mudam todo dia ficam fora do hash cadastral (ver `docs/spec/07-fonte-inoa.md`).
- Eventos e tópicos seguem `docs/spec/09-eventos.md`. Contratos com compatibilidade para trás.
- Commits pequenos, um por tarefa. Atualize `docs/spec/` quando uma decisão mudar.

## Estrutura alvo da solução

```
src/
  InstrumentManager.Contracts      eventos, DTOs, schemas
  InstrumentManager.Domain         modelo canônico, survivorship, identidade (sem I/O)
  InstrumentManager.Sources        IInstrumentSource, IInstrumentMapper, adaptadores
  InstrumentManager.Sdk.Enrichers  IFacetEnricher, IFacetMapper
  InstrumentManager.Streaming      (opcional) Streaming Gateway
  Services: Connectors.Host, Landing, Normalizer, Master, Quality,
            CorporateActions, Pricing, Enrichers.Host, RelatedProducts,
            Query.Api, Distribution, Admin.Api, Admin.Web (React)
tests/
samples/
docs/
.kiro/specs/<spec>/                requirements, design, tasks
scripts/task.sh                    extrai um bloco: ./scripts/task.sh <spec> <ID>
```

Na Fase 0 as fronteiras existem no código e nos contratos, mas poucos hosts são implantados: ingestão (Connectors, Landing, Normalizer), núcleo (Master, Quality) e Query API.

## Fase 0 (esqueleto ponta a ponta)

Escopo: ações, units, BDRs, FIIs, ETFs e CDB, com o Inoa como fonte. Ordem sugerida:

1. `Contracts` e `Domain`: tipos canônicos e o engine de survivorship, com os casos de teste de `docs/spec/04-survivorship.md`.
2. Resolução de identidade: `Instrument_Aliases` (PostgreSQL, índice único parcial), cascata e testes (ENBR3 e ENBR3F com o mesmo ISIN).
3. `InoaMapper` para ações e CDB, usando `samples/inoa/` como fixtures.
4. Landing e adaptador de entrada (arquivo e Kafka) pelo contrato `IInstrumentSource`.
5. Master: claims, campos consolidados, histórico em dois relógios e outbox.
6. Query API: consulta por `instrument_id` e por alias.

Critérios de saída: cadastro consultável por identificador, histórico, reprocessamento a partir do Landing e testes das regras de decisão.

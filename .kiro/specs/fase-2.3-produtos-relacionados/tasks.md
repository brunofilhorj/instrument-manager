# Tasks — Fase 2.3 (produtos relacionados)

Ordem sequencial. Cada tarefa termina com build + testes verdes. Um commit pequeno por task, só quando o usuário pedir.

**Pré-requisito:** `fase-2.1-esteira-enriquecimento` T-16. Se não estiver concluída, avise e pare.

**Como executar:** `./scripts/task.sh fase-2.3-produtos-relacionados T-NN` — extrai só o bloco. Não abra este arquivo inteiro.

| Grupo | Foco | Tasks |
|------|------|-------|
| 1 | Modelo | T-01 → T-02 |
| 2 | Ingestão | T-03 → T-05 |
| 3 | Consulta e Web | T-06 → T-07 |
| 4 | Fechamento | T-08 |

---

## Grupo 1 — Modelo

- [ ] T-01 — ProductDefinition no Registry

**Objetivo:** Descrever qualquer produto por configuração.

**Entradas:** `requirements.md` §1; `design.md` (decisões 2, 3, 12 e Semente)

**Passos:**
1. Confirmar com o usuário os termos de cada definição da semente antes de fixar os schemas (perguntas abaixo).
2. Tipo `ProductDefinition` no Domain e no Registry, com validação dos schemas.
3. Semente das quatro definições.
4. Testes: definição nova, schema aberto recusado.

**Perguntas para o time de produtos** (os termos propostos estão no `design.md`, Semente das definições). Nenhuma resposta ou exemplo deve trazer dado de cliente.

*Todos os produtos*
1. Que sistema é dono do dado? Cada operação e cada oferta têm um código estável nele?
2. Como ele identifica o ativo: ticker, ISIN, CETIP, CNPJ ou código próprio?
3. Quais campos descrevem a operação? Quais são obrigatórios, e quais podem mudar depois de criada?
4. O que a oferta traz: preço ou taxa, mínimo, múltiplo, quantidade disponível, período, liquidação? Há outra condição?
5. Com que frequência a oferta muda? Alguma mudança pode valer sem aprovação?
6. Quando some da consulta: no vencimento, no fim do período, ao esgotar?
7. Quem pode ver cada produto e cada oferta?
8. Há um exemplo real (print, planilha ou arquivo)?

*BTC (`SecuritiesLending`)*
1. O que se mostra é a oferta da corretora para doar, para tomar ou as duas?
2. A taxa é a do doador, a do tomador ou as duas? É anual?
3. Além de reversível ao doador e ao tomador, o que define a operação: prazo, carência, renovação?
4. Existe um registro por oferta, ou só a taxa do dia por ativo? No segundo caso, é um dado do ativo, não um produto.

*COE (`StructuredNote`)*
1. As modalidades são só nominal protegido e nominal em risco? O percentual protegido é sempre informado?
2. Como a origem descreve o resultado: por parâmetros (cupom, participação, barreira, teto, datas de observação) ou só por texto e documento?
3. Quais ativos ou índices aparecem como referência, e quais ficam fora do cadastro? Pode ser uma cesta com pesos?
4. O próprio COE é cadastrado no Inoa? Tem código antes do fim da distribuição?
5. Pode encerrar antes do vencimento (autocall)? A origem avisa?

*Opção flexível (`FlexibleOption`)*
1. Quais estruturas são oferecidas (ex.: Call Spread, Collar)? O nome delas é padronizado?
2. Uma estrutura pode incluir uma perna que não é opção, como a própria ação?
3. O que cada perna traz: tipo, estilo, strike, quantidade, prêmio? O strike é em reais ou em percentual do preço à vista?
4. Que tipos de barreira existem, e que dados cada um exige (nível, sentido, período de observação, rebate)?
5. A liquidação é física ou financeira? Proventos ajustam o strike?

*Termo (`Forward`)*
1. O prazo vem em dias ou como data de vencimento?
2. O preço a termo vem pronto ou como taxa sobre o preço à vista?
3. A corretora publica uma taxa por ativo e prazo, ou cada operação? No primeiro caso, é uma oferta com vários prazos.
4. A liquidação antecipada é permitida, e isso aparece na oferta?

*Renda fixa* (o que se vende é o próprio ativo)
1. A corretora quer mostrar estas ofertas por aqui? De quais classes (CDB, LCI, LCA, debênture, CRI, CRA, Tesouro)?
2. A oferta se refere a um título já emitido, com código, ou a uma condição que vira título na aplicação (ex.: "CDB Banco Alfa, 2 anos, 110% do CDI")? No segundo caso, cada aplicação gera um código novo?
3. É emissão primária, mercado secundário ou os dois? No secundário, a oferta traz taxa, PU ou ambos?
4. O mesmo título pode ter ofertas simultâneas, por exemplo com taxa por faixa de valor ou por canal?

*Fundos* (o que se vende é o próprio ativo)
1. A corretora quer mostrar os fundos por aqui? Quais: só os não listados, ou também FII e ETF em oferta pública?
2. Como a origem identifica o fundo: CNPJ do fundo, da classe ou código da subclasse (CVM 175)?
3. O que é da distribuição da corretora, e não do cadastro do fundo: aplicação mínima, movimentação mínima, horário limite, taxa própria?
4. Como se informa que está aberto, fechado para captação ou só para quem já é cotista? O fechamento tem data?
5. Público-alvo (geral, qualificado, profissional) e risco vêm da origem? São só para exibir? A regra de adequação ao cliente fica no sistema de venda.
6. Há fundo com período de captação e chamada de capital (FIP, FIDC)?
7. De onde vem o cadastro de fundos? O exemplo do Inoa (`samples/inoa/funds.json`) é quase vazio; precisamos de um payload completo.

**O que as respostas decidem antes da T-02:**
- *Título já emitido ou fundo:* a oferta pode apontar direto para o instrumento, o que o modelo atual não permite (toda oferta passa por um produto).
- *Condição que vira título:* o produto seria a origem de vários instrumentos, relação que também não existe hoje.
- *Ativo fora do cadastro:* a oferta fica pendente. Do Inoa entram hoje ações, units, BDRs, FIIs, ETFs e CDB; as demais classes precisariam ser antecipadas.

Se só parte estiver respondida, comece pelas definições já claras. As demais entram depois como versão nova no Registry.

**Saída:** Definições carregadas pelo host Enrichment.

---

- [ ] T-02 — Produto, componente e oferta no Domain

**Objetivo:** Regras puras do modelo.

**Entradas:** T-01; `requirements.md` §2 e §3; `design.md` (decisões 4, 5, 9 e 10)

**Passos:**
1. Records e validadores de produto (termos, papéis, quantidades, datas) e de oferta (preço ou taxa, limites, período).
2. Disponibilidade da oferta e `matured` com `TimeProvider`.
3. Detecção de fechamento puro.
4. JSON Schemas e semente dos tipos `relatedProducts` e `productOfferings`, ambos `Manual`.
5. Fixtures sintéticos: Call Spread, BTC, COE com índice, termo e ofertas.

**Saída:** Regras testadas com os fixtures.

---

## Grupo 2 — Ingestão

- [ ] T-03 — Aplicar produto

**Objetivo:** Produto aprovado gravado e ligado aos instrumentos.

**Entradas:** T-02; `design.md` (decisões 1, 6, 8, 11 e 13)

**Passos:**
1. Biblioteca `InstrumentManager.RelatedProducts` com as tabelas e histórico.
2. Handler de `relatedProducts` e `related-product.changed` (C#, Avro e tópico).
3. Componente sem instrumento e ligação posterior sem nova aprovação.
4. Integração: Call Spread, COE com índice, referência obrigatória pendente.

**Saída:** Produtos dos quatro fixtures aplicados pelo mesmo código.

---

- [ ] T-04 — Aplicar oferta e dependência pendente

**Objetivo:** Oferta ligada ao produto, em qualquer ordem de chegada.

**Entradas:** T-03; `requirements.md` §3; `design.md` (decisões 5 e 7)

**Passos:**
1. `PendingDependency` na esteira, com reavaliação e prazo.
2. Handler de `productOfferings` e `product-offering.changed`.
3. Integração: oferta antes do produto, duas ofertas, vencida a espera.

**Saída:** Critério de oferta antes do produto verde.

---

- [ ] T-05 — Ciclo de vida

**Objetivo:** Fechar, suspender e reabrir com a aprovação certa.

**Entradas:** T-04; `design.md` (decisões 9 e 10)

**Passos:**
1. Fechamento e suspensão sem aprovação quando só o estado muda.
2. Fechamento com outra mudança e reabertura seguem a política.
3. Produto fechado ou vencido torna a oferta indisponível.
4. Item fora de ordem é recusado.

**Saída:** Critério de oferta suspensa verde.

---

## Grupo 3 — Consulta e Web

- [ ] T-06 — Consulta de produtos e ofertas

**Objetivo:** Do instrumento ao produto e à oferta.

**Entradas:** T-05; `requirements.md` §4

**Passos:**
1. `include=relatedProducts` e `include=productOfferings`, sem repetir produto com várias pernas no mesmo ativo.
2. Endpoints de `/products`, paginados, com a audiência de cada tipo.
3. Coleção `.http`.

**Saída:** Critérios de Call Spread e oferta verdes na API.

---

- [ ] T-07 — Produtos na Admin.Web

**Objetivo:** Curador entende o que está aprovando.

**Entradas:** T-05; telas de aprovação da 2.1

**Passos:**
1. Detalhe de produto (pernas, instrumentos, termos) e de oferta (preço, limites, período, produto), com a diferença para o atual.
2. Propor `ProductDefinition`.
3. Vitest.

**Saída:** Call Spread e oferta aprovados pela Web no compose.

---

## Grupo 4 — Fechamento

- [ ] T-08 — Observabilidade, roteiro e critérios de saída

**Objetivo:** Fechar a fase.

**Entradas:** `requirements.md` §5; `ops/grafana/`; README; `docs/spec/`

**Passos:**
1. Métricas: produtos por definição e estado, ofertas disponíveis, componentes sem instrumento, dependências pendentes.
2. Roteiro do README com os quatro fixtures.
3. Testes dos critérios sem cobertura; `docs/spec/`, checklist e roadmap.

**Saída:** Suíte completa verde; roteiro executado do zero.

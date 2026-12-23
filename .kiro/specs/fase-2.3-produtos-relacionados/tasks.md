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

**Perguntas para o time de produtos** (os termos propostos estão no `design.md`, Semente das definições):

Para todos os produtos:
- Quais campos faltam ou sobram nos termos propostos? Quais são obrigatórios?
- Além de preço ou taxa, quantidades e período, que condições a oferta traz?
- Há um exemplo real (print, planilha ou arquivo), sem dado de cliente?
- Como o sistema de origem identifica o ativo: ticker, ISIN ou código próprio?

Por produto:
- **BTC (`SecuritiesLending`):** a taxa da oferta é do doador, do tomador ou as duas? Reversível ao doador e reversível ao tomador bastam para descrever a operação?
- **COE (`StructuredNote`):** as modalidades são só nominal protegido e nominal em risco? O próprio COE é cadastrado no Inoa? Quais ativos ou índices de referência aparecem, e quais ficam fora do cadastro?
- **Opção flexível (`FlexibleOption`):** quais estruturas são oferecidas (ex.: Call Spread, Collar)? Que tipos de barreira existem, e que dados cada um exige?
- **Termo (`Forward`):** o prazo vem em dias ou como data de vencimento? O preço a termo é informado pronto ou como taxa sobre o preço à vista?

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

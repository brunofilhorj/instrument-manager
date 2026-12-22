# Fase 2.3 — Produtos relacionados

## Visão geral

- **O quê:** modelo e ingestão de qualquer produto ligado a instrumentos (BTC, COE, opções flexíveis, termo, operação estruturada), separando o que o produto é, a operação criada e o que a corretora oferece ao cliente.
- **Por quê:** quem consulta PETR4 quer ver as operações sobre ela e o que está disponível para negociar.
- **Pré-requisito:** Fase 2.1 concluída. Não depende da 2.2.
- **Fonte:** nenhuma fonte real definida. A fase usa dados sintéticos no contrato genérico.
- **Fora do escopo:** contratação, ordem, posição ou qualquer dado de cliente; cálculo de payoff ou de preço; integração real; snapshot que fecha ausentes; estatística de mercado do BTC da B3, que será outro tipo de enriquecimento.

## Modelo

| Entidade | Responde | Exemplo |
| --- | --- | --- |
| `ProductDefinition` | O que é? | Opções Flexíveis: termos e papéis permitidos |
| `Product` | Qual operação foi criada? | Call Spread PETR4, strike 30/35, vencimento 30/06/2027 |
| `ProductComponent` | Do que é formada e a que instrumento se liga? | Compra call 30 e venda call 35, ambas sobre PETR4 |
| `ProductOffering` | O que está à venda? | Preço, quantidade mínima, período de distribuição e condições |

```
ProductDefinition 1 ── n Product 1 ── n ProductComponent n ── 0..1 Instrument
                             1 ── n ProductOffering
                             0..1 ── Instrument (quando o próprio produto é cadastrado)
```

## Decisões de partida

1. O sistema de origem é dono da operação e da oferta. Guardamos uma cópia e nunca o chamamos.
2. A definição é configuração nossa, no Registry, porque carrega os schemas que validam as demais.
3. Produto e oferta entram em `Manual` por padrão.
4. Nenhum dado de cliente é aceito.

## Requisitos

### 1. Definição

1.1. `ProductDefinition` no Registry: código, nome, descrição, schema dos termos, papéis de componente (quantidade mínima e máxima, schema dos termos, se exige instrumento) e schema das condições de oferta.

1.2. Semente: `SecuritiesLending` (BTC), `StructuredNote` (COE), `FlexibleOption` (opções flexíveis) e `Forward` (termo). Tipo novo é configuração, sem deploy.

### 2. Produto e componentes

2.1. Produto: definição, nome, estrutura (ex.: `CallSpread`), estado (`Active`, `Closed`, `Cancelled`), início, vencimento, termos e componentes.

2.2. Componente: papel, instrumento, lado (`Buy` ou `Sell`), quantidade ou proporção e termos (tipo de opção, strike, barreira).

2.3. A opção flexível não precisa existir no cadastro: o componente se liga ao subjacente. Referência obrigatória não encontrada deixa o produto pendente. Quando a definição permite (ex.: índice de um COE), o componente guarda o identificador e se liga depois.

2.4. Termos fora do schema, papel não permitido, quantidade de componentes errada ou vencimento antes do início recusam o item.

### 3. Oferta

3.1. Oferta: produto, preço ou taxa, moeda, quantidade mínima, máxima e múltiplo, aplicação mínima, quantidade disponível, período de distribuição, liquidação, condições e link do documento. Preço ou taxa é obrigatório; os limites são opcionais.

3.2. Um produto tem várias ofertas, com vigências próprias. Preço de oferta nunca vira preço do instrumento nem do produto.

3.3. Estado informado pela origem: `Open`, `Suspended` ou `Closed`. Só está disponível a oferta `Open`, dentro do período, de produto `Active`.

3.4. Oferta que chega antes do produto espera por ele e segue sozinha.

3.5. Fechamento ou suspensão vale sem aprovação.

### 4. Consulta e eventos

4.1. `include=relatedProducts` devolve os produtos ativos ligados ao instrumento, com o papel dele. `include=productOfferings` acrescenta as ofertas disponíveis. Cada um tem audiência própria.

4.2. `GET /products/{id}`, `GET /products?definition=&instrumentId=&state=` e `GET /products/{id}/offerings`.

4.3. Mudança aplicada emite `related-product.changed` ou `product-offering.changed`.

### 5. Critérios de aceite e de saída

- **Call Spread:** a operação do exemplo, com dois componentes sobre PETR4, aprovada, aparece uma vez no `include=relatedProducts` de PETR4, com as duas pernas.
- **Oferta:** duas ofertas do mesmo produto; só a que está no período aparece como disponível, e a suspensa some sem aprovação.
- **BTC, COE e termo:** um fixture de cada entra pelo mesmo contrato, sem código por tipo.
- **COE com índice** fora do cadastro é aplicado com a ligação em aberto.
- **Oferta antes do produto** é aplicada depois dele, sem reenvio.
- **Definição nova**, criada só no Registry, aceita um produto.
- Conteúdo com campo não previsto no schema é recusado.
- Roteiro do README executado do zero no compose.

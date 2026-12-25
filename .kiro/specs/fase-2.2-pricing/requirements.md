# Fase 2.2 — Pricing

## Visão geral

- **O quê:** o tipo de enriquecimento `pricing`. Qualquer fonte manda uma foto de preço do instrumento; a esteira valida, aplica e a consulta devolve o preço vigente e o histórico.
- **Por quê:** é o primeiro enriquecimento útil e prova que a esteira atende dado frequente.
- **Pré-requisito:** Fase 2.1 concluída (`.kiro/specs/fase-2.1-esteira-enriquecimento`).
- **Fonte:** nenhuma fonte real definida. A fase usa dados sintéticos no contrato genérico. Fonte real entra depois com perfil, política de seleção e, se o formato for próprio, um mapeador.
- **Fora do escopo:** comparação entre preço de mercado e de modelo, fechamento derivado, calendário de pregão, Redis, throttle, ajuste por evento corporativo, cálculo de curva, desvio padrão e intervalo indicativo, duration, % do PU par, ajuste de derivativos e contratos em aberto.

## Campos

| Grupo | Campo | Obrigatório | Observação |
| --- | --- | --- | --- |
| Essencial | `asOf` | Sim | Data e hora de referência, com fuso |
| Essencial | `currency` | Sim | ISO 4217 |
| Essencial | `basis` | Sim | `Market`, `Model` ou `Indicative` |
| Essencial | `prices[]` | Sim, ao menos um | `type`, `value` e `unit` |
| Pregão | `prices[].type` | — | `Last`, `Close`, `Open`, `High`, `Low`, `Average` |
| Ofertas | `prices[].type` | — | `Bid`, `Ask` |
| Avaliado | `prices[].type` | — | `Reference`: PU, cota ou preço teórico |
| Unidade | `prices[].unit` | Sim | `PerUnit` ou `PercentOfPar` |
| Liquidez | `quantity`, `financialVolume`, `trades` | Não | Do dia de referência |
| Renda fixa | `rate` | Não | `value`, `kind` (`Yield`, `SpreadOverIndexer`, `PercentOfIndexer`) e `indexer` |
| Rastreio | `referenceDate`, `runId` | Não | Dia do dado e execução do modelo |

Fonte e hora de recebimento são gravadas por nós. A variação percentual é calculada, nunca recebida.

## Requisitos

### 1. Observação

1.1. Cada foto aplicada vira observações imutáveis, uma por tipo de preço, com fonte, base, unidade, moeda, `asOf` e hora de recebimento.

1.2. A foto é decidida inteira: um valor inválido recusa todos.

1.3. Reenvio idêntico não duplica. Correção da fonte para o mesmo `asOf` entra como observação nova, e vale a recebida por último.

### 2. Validação

| Motivo | Resultado |
| --- | --- |
| `NonPositive`: preço zero ou negativo | `Invalid` |
| `CurrencyMismatch`: moeda diferente da do instrumento | `Invalid` |
| `CurrencyUnknown`: a moeda do instrumento ainda não é conhecida | `Suspect` |
| `FutureAsOf`: além da tolerância de relógio | `Invalid` |
| `TooOld`: além da idade máxima aceita | `Invalid` |
| `DuplicateType`: mesmo tipo e unidade repetidos na foto | `Invalid` |
| `JumpFromLastGood`: variação acima do limiar da classe | `Suspect` |
| `InconsistentRange`: `Low` maior que `High`, ou preço de pregão fora da faixa | `Suspect` |
| `CrossedQuote`: `Bid` maior que `Ask` | `Suspect` |

2.1. A política padrão é `ManualOnException`: suspeito vai para aprovação e inválido é recusado.

2.2. Taxa pode ser zero ou negativa e não passa pelas regras de preço.

2.3. **Critérios de aceite:** vigente em 10,00 e chega 0,00: recusado; chega 1000,00: em aprovação, vigente continua 10,00; a fonte insiste em 20,00: uma só aprovação aberta e, aprovada, o vigente vira 20,00 e os seguintes próximos de 20,00 entram sozinhos.

### 3. Preço vigente

3.1. A política de seleção (classe × tipo de preço) lista fonte e base por prioridade, com idade máxima. O vigente é a primeira observação elegível.

3.2. Sem elegível, o último vigente continua, marcado como defasado, e depois do prazo da política fica indisponível.

3.3. Sem política para a classe e o tipo, a observação é guardada e nada é selecionado. O motivo aparece na consulta e em métrica.

3.4. O vigente é por instrumento, tipo e unidade. PU e percentual do par nunca concorrem entre si.

3.5. A troca que depende só do tempo (a prioritária envelhece, a escolha do curador vence) acontece sem esperar observação nova.

3.6. **Critério de aceite:** com duas fontes ativas, vence a prioritária; envelhecida, vence a segunda, mesmo sem chegar observação nova, e sai `price.updated`; envelhecidas as duas, defasado e depois indisponível.

### 4. Divergência entre fontes

4.1. Observações ativas de fontes diferentes, comparáveis entre si (mesmo instrumento, tipo, base, unidade, moeda e momento), são comparadas a cada observação nova.

4.2. Diferença acima do limiar da classe marca o vigente como divergente e abre issue `PriceDivergence` na Quality, com aviso ao curador. Há dois níveis: atenção (criticidade `Normal`) e crítico (`Critical`), cada um com o SLA correspondente.

4.3. A fonte prioritária continua vigente enquanto ninguém decide. O curador confirma o vigente ou escolhe a outra fonte até uma data.

4.4. Há uma issue aberta por instrumento, tipo de preço e unidade, atualizada com os valores mais recentes. Se as fontes voltam a concordar, a issue fecha sozinha e o registro fica no histórico.

4.5. **Critérios de aceite:**
- Prioritária em 10,00 e segunda em 10,02: sem divergência.
- 10,00 contra 10,30: vigente 10,00 marcado divergente, issue de atenção e aviso.
- 10,00 contra 12,00: o mesmo, com criticidade crítica.
- O curador escolhe a segunda fonte: o vigente passa a 12,00 e volta à prioritária no fim da validade, mesmo sem observação nova.
- Nova rodada divergente não abre outra issue; rodada concordante fecha a aberta.
- Divergência em `PerUnit` e em `PercentOfPar` do mesmo tipo são duas issues, decididas em separado.

### 5. Consulta e eventos

5.1. `include=pricing` devolve o vigente por tipo e unidade, com fonte, base, unidade, `asOf`, defasagem, estado e marca de divergência (com os valores comparados), e a variação sobre o fechamento anterior quando houver.

5.2. `GET /instruments/{id}/prices?type=&unit=&source=&from=&to=` devolve o histórico paginado.

5.3. Mudança do vigente, ou da marca de divergência, emite `price.updated`. Observação que não muda nada disso não emite.

### 6. Preparo da esteira e da identidade

6.1. Uma fonte pode identificar o instrumento só pelo código dela (`INTERNAL_CODE` ou `BBG_TICKER`), desde que o código já seja alias gravado por essa mesma fonte. O código de uma fonte nunca resolve item de outra.

6.2. A regra de um tipo pode usar o que já está gravado para o instrumento, de qualquer fonte, e os dados básicos dele (classe e moeda).

6.3. O prazo em que uma recusa vale para os itens equivalentes pode variar por item.

6.4. **Critérios de aceite:**
- Item com ISIN e `INTERNAL_CODE` de fonte autorizada grava o alias; o seguinte, só com o `INTERNAL_CODE`, resolve. O mesmo código vindo de outra fonte fica pendente.
- `INTERNAL_CODE` e ISIN que apontam para instrumentos diferentes vão para a quarentena.
- Um tipo fictício de teste, sem relação com preço, usa os itens 6.2 e 6.3.
- Tipos sem essas regras se comportam como na 2.1, com os mesmos testes verdes.

### 7. Critérios de saída

- Preço de uma fonte sintética entra só com configuração e aparece no `include=pricing`.
- Valor absurdo nunca vira vigente sem aprovação.
- Divergência entre duas fontes avisa o curador e é decidida pela Admin.Web.
- Fora do preparo da seção 6, a 2.2 não altera a esteira da 2.1. Nada na esteira cita preço.
- Roteiro do README executado do zero no compose.

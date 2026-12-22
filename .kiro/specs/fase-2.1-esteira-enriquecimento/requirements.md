# Fase 2.1 — Esteira de enriquecimento

## Visão geral

- **O quê:** uma esteira única por onde entra qualquer enriquecimento de instrumento (preço, produto relacionado, campo cadastral de outra fonte, análise), seja qual for o produtor. O item é identificado, validado e, conforme a política, aplicado, enviado para aprovação ou recusado.
- **Por quê:** o código da Fase 1 conhece as fontes pelo nome, e fonte nova exige mudar vários hosts. O enriquecimento precisa depender do **tipo** do dado, nunca de quem o produz.
- **Pré-requisito:** Fase 2.0 concluída (`.kiro/specs/fase-2.0-base-pre-producao`).
- **Depois dela:** a 2.2 (`fase-2.2-pricing`) e a 2.3 (`fase-2.3-produtos-relacionados`) são os primeiros tipos reais e não mudam a esteira.
- **Fora do escopo:** regras de preço (2.2); modelo de produto e oferta (2.3); integração com fonte real; Connectors.Host; entrada por HTTP; audiência de parceiro.

## Decisões de partida

Tomadas com o usuário ao dividir a Fase 2 em três.

1. **A fonte é um dado.** Nenhuma regra da esteira cita um produtor.
2. **A aprovação é configurável** por tipo, fonte e classe: `Automatic`, `ManualOnException` ou `Manual`. Sem regra, vale `Manual`.
3. **A validação nunca é dispensada**, nem em `Automatic`.
4. **Campo cadastral de outra fonte passa pela mesma esteira** e, aprovado, vira claim. A survivorship continua decidindo o valor.

## Requisitos

### 1. Fonte sem código fixo

1.1. Nome de fonte só aparece na pasta do próprio mapeador (`Sources/<Fonte>`), na semente do Registry, em configuração e em testes. Os hosts escolhem o mapeador pelo formato e o perfil pelo `SourceId`.

1.2. Todo `SourceProfile` ativo no Registry é carregado pelos hosts, inclusive o criado com o host no ar.

1.3. Os tipos de alias que a fonte pode acrescentar ficam no perfil (`AliasTypes`, opcional). Sem o campo, só fonte que cria instrumento acrescenta aliases.

1.4. **Critérios de aceite:**
- Um perfil novo, aprovado no Registry com os hosts no ar, passa a valer sem reiniciar.
- Um teste falha se o nome de uma fonte aparecer fora dos lugares do item 1.1.
- Com perfis sem `AliasTypes`, o Inoa acrescenta um código novo a um instrumento existente e a Nelogica não.
- Uma fonte que não cria instrumento, com `INTERNAL_CODE` liberado, tem só esse tipo gravado como alias.
- Inoa e Nelogica se comportam como na Fase 1, com os mesmos testes verdes.

### 2. Lote com erro não trava a fila

2.1. Falha num lote não impede os seguintes. O lote é repetido com espera crescente e, esgotadas as tentativas, vai para quarentena com motivo, métrica e comando de reprocessamento.

2.2. **Critério de aceite:** com um lote de formato desconhecido entre dois lotes bons, os dois bons são processados e o ruim termina em quarentena.

### 3. Tipo e contrato de enriquecimento

3.1. Cada tipo é registrado no Registry (`EnrichmentType`): nome, versão, schema do conteúdo, forma (`State`, `Series` ou `Links`), destino (`Facet` ou `Claims`), criticidade e audiências. Tipo não registrado é recusado com motivo.

3.2. O contrato de entrada é um só: tipo, versão, chave do item na fonte, operação (`Upsert` ou `Close`), referências a instrumentos, data da observação e conteúdo.

3.3. Um item referencia zero, um ou vários instrumentos. Não precisa trazer classe, nome nem moeda.

3.4. A entrada é pelo tópico genérico, por arquivo no formato canônico ou por mapeador próprio de um formato. Todas gravam no Landing antes de confirmar.

3.5. **Critério de aceite:** um item só com ticker e conteúdo é aceito; conteúdo fora do schema é recusado com o caminho do erro.

### 4. Esteira e aprovação

4.1. Fluxo: recebido → referências resolvidas → validado → política → aplicado, em aprovação ou recusado. Cada item guarda estado, motivos, política usada e quem decidiu.

4.2. A validação classifica o item em `Valid`, `Suspect` ou `Invalid`:

| Política | `Valid` | `Suspect` | `Invalid` |
| --- | --- | --- | --- |
| `Automatic` | Aplica | Recusa | Recusa |
| `ManualOnException` | Aplica | Aprovação | Recusa |
| `Manual` | Aprovação | Aprovação | Recusa |

4.3. O modo da fonte vale antes da política: `Off` descarta com motivo, `Shadow` valida e registra o que aconteceria sem aplicar nem abrir aprovação, `Active` segue a política.

4.4. Conteúdo igual ao já aplicado só renova a data, sem nova aprovação. Conteúdo igual ao último recusado continua recusado, sem reabrir.

4.5. Em `State` e `Links`, um item novo substitui o que estava em aprovação para a mesma chave. Decisão sobre um item substituído é recusada com conflito. Em `Series`, ver decisão 13 do design.

4.6. `Close` válido é aplicado sem aprovação por padrão, porque retirar um dado é o lado seguro. A política pode exigir aprovação.

4.7. **Critérios de aceite:** cada célula da tabela 4.2 e cada modo do 4.3 têm teste; reenvio de conteúdo aplicado ou recusado não abre issue; decidir um item substituído devolve `409`.

### 5. Referência pendente

5.1. Item cuja referência obrigatória não resolve fica pendente, sem criar instrumento, e segue sozinho quando o alias chega.

5.2. Há uma pendência por fonte, tipo e chave do item; a mais nova substitui a anterior. Vencido o prazo do perfil, abre issue `PendingReference`.

5.3. **Critérios de aceite:** item que chega antes do instrumento é aplicado depois do cadastro, sem reenvio; pendência vencida abre issue e não cria instrumento.

### 6. Campo cadastral por outra fonte

6.1. Claim `Active` de fonte que não cria instrumento entra na esteira como o tipo `instrumentAttributes`. Aprovado, segue ao Master como claim da fonte original. Claim `Shadow` continua no comparador da Fase 1.

6.2. **Critério de aceite:** `issuer.cnpj` de uma fonte sintética fica em aprovação; aprovado, vira claim e é resolvido pela survivorship; recusado, nada muda.

### 7. Curadoria e consulta

7.1. A Admin.Web mostra na mesma fila os itens em aprovação, com fonte, tipo, instrumentos, motivos e a diferença para o valor atual. Curador aprova ou recusa (motivo obrigatório na recusa), um a um ou em seleção.

7.2. Tipos, políticas e perfis de fonte são propostos e aprovados pela Admin.Web.

7.3. A Query API aceita `include=<tipo>[,<tipo>]`. Tipo não registrado devolve `400`. Audiência sem autorização recebe a resposta sem o tipo.

### 8. Critérios de saída

- Um tipo fictício, de uma fonte fictícia, entra pelo tópico genérico **só com configuração no Registry**, é aprovado na Admin.Web e aparece no `include=`.
- O mesmo tipo muda para `Automatic` por aprovação no Registry e o item seguinte é aplicado direto.
- Lote com erro não trava a fila e referência pendente se resolve sozinha.
- Métricas por tipo, fonte e estado, idade da fila de aprovação e das pendências, com painel e alerta.
- Roteiro do README executado do zero no compose.

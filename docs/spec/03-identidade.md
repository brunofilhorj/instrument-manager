# Identidade

## Identidade dos instrumentos

Todo instrumento tem um identificador próprio (UUID v7, ordenado no tempo, com `Guid.CreateVersion7()` no .NET) e uma tabela `Instrument_Aliases` que liga qualquer código externo a ele. Esta é a definição de identidade do sistema. Com ela, qualquer identificador que uma fonte use (inclusive o do Pricing externo) é resolvido pelos aliases, desde que o tipo esteja cadastrado.

| Campo | Papel | Ajuste |
| --- | --- | --- |
| `alias_id` | Chave primária | — |
| `instrument_id` | UUID v7 do instrumento | Aponta para a linha negociável (ver ajuste 1). |
| `id_type` | B3_SECURITY_ID, ISIN, TICKER, CETIP_CODE, SELIC_CODE, CVM_CNPJ_SUBCLASS, ANBIMA_CODE | Somam-se VENDOR_ID, INTERNAL_CODE, BBG_TICKER e SYNTHETIC_HASH. Os tipos são cadastrados no Registry. |
| `id_value` | O código na fonte | Normalizado por tipo (CNPJ com 14 dígitos, caixa, espaços). |
| `source_system` | Quem informou | Guarda a primeira fonte. As demais que afirmam o mesmo alias ficam nos claims. |
| `valid_from`, `valid_to` | Histórico de trocas | Em derivativos, valid_to é o vencimento, porque códigos de série são reaproveitados. |

## Ajustes à proposta

1. **Grão: papel e linha negociável.** O ISIN identifica o papel, não a linha: ENBR3 e ENBR3F têm o mesmo ISIN (BRENBRACNOR2) e securityID diferentes. O ISIN resolve para um Security, e o alias de linha (B3_SECURITY_ID, ticker) escolhe o instrumento. A regra de unicidade vale para todos os tipos, menos ISIN. Lote e tick pertencem à linha. O fracionário não é outro valor mobiliário, e sim outro livro de negociação: ticker, securityID e preço são dele, e na custódia as posições se juntam por ISIN e `distributionNumber`. Quem consolida posição usa o Security, não o instrumento.
2. **Ordem da cascata.** Primeiro o VENDOR_ID, sempre escopado pela fonte; depois os identificadores de linha (B3_SECURITY_ID, CETIP_CODE, SELIC_CODE, CVM_CNPJ_SUBCLASS, ANBIMA_CODE), os códigos da própria fonte (INTERNAL_CODE e BBG_TICKER, também escopados; Fase 2.2), o ISIN (desambiguado por ticker e segmento quando houver mais de uma linha), TICKER com venue e vigência, e por último o SYNTHETIC_HASH. A ordem é configurável por classe de ativo.
3. **Unicidade por escopo do tipo.** Tipos globais (B3_SECURITY_ID, CETIP_CODE, SELIC_CODE): único em (id_type, id_value) com valid_to nulo, por índice parcial no PostgreSQL. Tipos de escopo de fonte (VENDOR_ID, INTERNAL_CODE, BBG_TICKER): único em (id_type, source_system, id_value). Sem isso, o id de um fornecedor colide com o de outro.
4. **Quem pode criar instrumento.** O passo de criar quando nenhum match é achado vale só para fontes de cadastro (Inoa). Fontes de preço e de faceta (Nelogica, Pricing externo, estratégias) só resolvem: sem match, a referência fica pendente por um prazo, é refeita quando o alias chegar e alerta ao expirar. Sem essa regra, um preço com só um ticker Bloomberg criaria um instrumento fantasma. Fica no escopo da fonte (`CanCreateInstruments`).
5. **Quem pode acrescentar aliases.** Fontes autorizadas por tipo acrescentam códigos a um instrumento já resolvido. A lista fica no perfil da fonte (`AliasTypes`, Fase 2.1); sem ela, só fonte que cria instrumento acrescenta. Se o Pricing mandar o ISIN e o código interno, o código interno vira alias. Trocar ou remover um alias existente (ex.: mudança de ISIN) é campo ultracrítico: Held.
6. **Proveniência.** A tabela de aliases é a projeção resolvida. Cada fonte continua gravando claims de identificador, o que preserva quem afirmou o quê e a regra de origem independente (UpstreamOrigin).
7. **Hash sintético só como último recurso.** As entradas são normalizadas (CNPJ com 14 dígitos, decimais com escala fixa, datas sem fuso). Dois CDBs distintos com termos idênticos colidem, e uma correção de termo muda o hash. Por isso ele é alias de baixa confiança, o VENDOR_ID continua sendo a identidade dentro da fonte, e colisão ou mudança vai para a curadoria. O CDB do Inoa já tem código CETIP, então o hash cobre só os casos sem código.
8. **Conflito vira quarentena.** Dois identificadores que apontam para instrumentos diferentes vão para a fila de curadoria, o mesmo fluxo de Pending e Held. Nada é mesclado nem sobrescrito sozinho. A quarentena emite `dq.conflict-detected` com categoria `Identity` (ver `09-eventos.md`).

9. **Referência de enriquecimento** (Fase 2.1, T-07). O item cita o instrumento só por identificadores, sem a classe. Vale a cascata padrão, sem criar instrumento, e os aliases permitidos pelo perfil são acrescentados. ISIN com mais de uma linha e sem ticker vai para a quarentena. Ticker desconhecido não casa só pelo ISIN: com ENBR3 cadastrada e ENBR3F não, o dado da ENBR3F espera em vez de cair na ENBR3.
10. **Referência pendente** (Fase 2.1, T-08). O item sem instrumento fica em `pending_references`, um por fonte, tipo e chave; o mais novo substitui o anterior e herda o prazo dele. Gravar um alias marca, na mesma transação, os itens que citam aquele código, e o Normalizer os tenta de novo. O prazo é o `PendingReferenceTtl` do perfil (padrão 3 dias). Vencido, abre uma issue `PendingReference` e o item continua esperando: se o instrumento aparecer, ele segue e a issue se encerra sozinha (`dq.conflict-cleared`). O descarte pela curadoria apaga o item. Vale também para o candidate de fonte que não cria instrumento. A referência opcional vencida é só esquecida, porque o item já seguiu sem ela.
11. **Código SELIC com vencimento** (Fase 2.4). O código SELIC se repete entre vencimentos do mesmo título, então o alias guarda `código@AAAAMMDD`. A composição fica em `SelicCode`, no Domain, para qualquer fonte. Sem vencimento não há alias SELIC, e quem cita o título só pelo código não o encontra: informa também o vencimento ou usa o ISIN.
12. **Código da fonte** (Fase 2.2). `INTERNAL_CODE` e `BBG_TICKER` só resolvem item da fonte que gravou o alias. Vêm antes do ISIN porque apontam uma linha, e o ISIN pode ter várias. Se discordarem de outro identificador, vai para a quarentena.
13. **Troca de `securityID`.** A B3 pode trocar o `securityID` de uma linha sem mudar ticker nem ISIN. O novo código com o mesmo ticker e o mesmo ISIN é o mesmo instrumento, e entra como alias. Vale só para o `B3_SECURITY_ID`: código CETIP ou SELIC novo para um ticker conhecido continua em quarentena, assim como o mesmo ticker com outro ISIN (troca de ISIN ou reuso do código). A bolsa só entra na comparação quando o alias a guarda, o que hoje não acontece.
    - **O mercado também precisa ser o mesmo.** Mesmo ticker e mesmo ISIN em outro mercado (ex.: um termo com o código da ação à vista) vão para a quarentena, em vez de se juntarem ao instrumento. O curador escolhe o instrumento ou descarta; criar outro não é opção, porque o ticker já tem dono. Sem o mercado de um dos lados, ou em renda fixa, a comparação não é feita.
    - **Aliases antigos continuam vigentes**, porque outros dados ainda os citam (as opções de PETR4 da amostra apontam para um `securityID` antigo). O `valid_from` do alias é o início da negociação da linha.
    - **Linha vigente.** Só uma linha por instrumento e fonte alimenta o cadastro; as outras só deixam os identificadores. A ordem é: a que já começou a negociar, a de último relato mais recente, a de início mais recente. "Já começou" compara o início com a data do relato, e não com o relógio, para o reprocessamento dar o mesmo resultado. A vigente fica em `instrument_current_line`, para que um lote só com linha antiga não sobrescreva o cadastro.
    - **`distributionNumber` não é identidade.** ISIN e distribuição formam a chave da posição em custódia, não do instrumento. Volta à pauta na Fase 4.2, com os eventos corporativos.
    - **Troca de ticker vai para a curadoria.** Em instrumento que não é renda fixa, ticker e `securityID` novos com o ISIN **e o mercado** de outro instrumento vão para a quarentena, porque a bolsa pode ter trocado o código. Em mercado diferente é outra linha e cria instrumento, como a ENBR3F (`OddLot`) ao lado da ENBR3 (`Cash`). O mercado é o `marketClassification` da criação, guardado em `instrument.market`; sem ele, vale o comportamento anterior. Renda fixa fica de fora porque um título pode ter várias linhas com o mesmo ISIN e mercado.
    - **O curador escolhe o instrumento ou diz que é outro.** Escolher acrescenta o ticker novo ao instrumento existente. Dizer que é outro (`CreateInstrument`) fica gravado na quarentena, e o próximo lote da fonte cria o instrumento. Vale para aquela fonte, aquele ticker e aquele ISIN, diante dos instrumentos que estavam na quarentena: outro ticker, ou outro instrumento com o mesmo ISIN e mercado, pede nova decisão. A opção só existe quando nenhum identificador da linha já tem dono; com o `VENDOR_ID` de um instrumento existente, resta escolher ou descartar. Descartar só fecha a quarentena, e o lote seguinte abre outra. A decisão vale só para a linha que o curador viu; as outras em quarentena esperam o próximo envio da fonte (`09-eventos.md`, `QuarantineId`).
    - **A decisão vale também para o campo.** `identifiers.TICKER` é crítico, mas o curador já aceitou o ticker novo: os claims com outro ticker, anteriores à decisão, saem da survivorship, e o campo muda no lote seguinte sem abrir segunda issue. Os claims continuam gravados. Ticker diferente que chegue depois da decisão volta a ser retido. A regra não vale para o ISIN: se ele mudar junto, o campo ainda pede decisão própria.
    - **O ticker antigo termina na troca.** Quando o curador escolhe o instrumento, o ticker antigo é encerrado no primeiro dia de negociação da linha nova (`tradingStartDate`), e o novo começa nesse dia. Sem essa data, vale o dia da decisão. Se a linha em conflito for a mais antiga (começou a negociar antes da vigente), é o ticker dela que entra já encerrado, e o atual não muda. Os `securityID` continuam vigentes. Renda fixa fica de fora, porque um título pode ter vários tickers.
    - **O ticker encerrado não volta com a linha antiga.** A fonte reenvia as linhas antigas. O `securityID` diz qual é o instrumento, e o ticker que ele já perdeu é ignorado na resolução, mesmo que hoje seja de outro instrumento. Quem só cita o ticker encerrado não encontra mais o instrumento: na consulta, use `asOf`; no enriquecimento, a referência fica pendente. O código liberado pode ser usado por outro instrumento.
    - **Em aberto: ticker novo com o mesmo `securityID`.** Não passa pela curadoria de identidade: o alias novo entra, o campo `identifiers.TICKER` fica retido, e o ticker antigo continua vigente depois da decisão.

## Pipeline de resolução

1. Extrai todos os identificadores do payload e normaliza por tipo.
2. Busca em cascata, na ordem da classe de ativo.
3. Decide: um match (vincula e acrescenta os aliases permitidos), conflito (quarentena) ou nenhum match (cria se a fonte puder; senão, referência pendente).
4. O dado segue com o instrument_id (claims, observações de preço ou facetas).

Quem executa: um módulo Identity Resolution dentro do Normalizer na Fase 0, dono da tabela de aliases, exposto como resolvedor com cache (ElastiCache). Ele pode virar serviço próprio quando as fontes de faceta crescerem. A criação do instrument_id é serializada pelo índice único (upsert), para evitar duas criações concorrentes do mesmo instrumento.

## Tipos de identificador

| Tipo | Escopo | Força | Origem |
| --- | --- | --- | --- |
| B3_SECURITY_ID | Global | Forte | Inoa (securityID) |
| CETIP_CODE | Global | Forte | Inoa (cetipCode) |
| SELIC_CODE | Global | Forte | Inoa (selicCode com maturityDate): `760199@20261201` |
| CVM_CNPJ_SUBCLASS | Global | Forte | Fundos (CNPJ da classe ou subclasse) |
| ANBIMA_CODE | Global | Forte | A definir |
| ISIN | Global, identifica o papel | Forte | Inoa |
| TICKER | Global, com venue e vigência | Média | Inoa, Nelogica |
| VENDOR_ID | Por fonte | Forte na fonte | Id do Inoa e da Nelogica |
| INTERNAL_CODE | Por fonte | Média | Ex.: DEB ABCD29 (Pricing externo) |
| BBG_TICKER | Por fonte | Média | Bloomberg |
| SYNTHETIC_HASH | Global | Fraca | Gerado |

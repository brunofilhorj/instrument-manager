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

1. **Grão: papel e linha negociável.** O ISIN identifica o papel, não a linha: ENBR3 e ENBR3F têm o mesmo ISIN (BRENBRACNOR2) e securityID diferentes. O ISIN resolve para um Security, e o alias de linha (B3_SECURITY_ID, ticker) escolhe o instrumento. A regra de unicidade vale para todos os tipos, menos ISIN. Lote e tick pertencem à linha.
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

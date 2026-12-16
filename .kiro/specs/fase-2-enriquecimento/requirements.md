# Fase 2 — Enriquecimento

## Visão geral

- **O quê:** a plataforma de enriquecimento do cadastro e os primeiros enriquecedores úteis. O Instrument Manager é o cadastro geral de ativos; enriquecer é acrescentar ao instrumento o que vem de fora dele, por dois caminhos:
  - **Cadastral:** outra fonte completa ou corrige campos do instrumento por claims, que concorrem na survivorship (ex.: a Nelogica traz o CNPJ que o Inoa não traz).
  - **Faceta:** informação que não é do cadastro e tem dono próprio, ligada ao instrumento por referência e servida com `include=` (preço, produtos relacionados; na Fase 3, pricing externo e análises).
- **Enriquecedores desta fase:** enriquecimento cadastral por campo; market data com controle de preço (Nelogica em Active, Inoa em Shadow); produtos relacionados (`relatedProducts`) com interface genérica e o empréstimo de ativos (BTC) da B3 como primeira fonte real.
- **Por quê:** a Fase 1 deixou o cadastro confiável e distribuível. O valor para quem consulta vem de, numa chamada só, ter o ativo com o preço vigente confiável e o que existe ligado a ele (ex.: `GET /instruments/ENBR3?include=pricing,relatedProducts`).
- **Pré-requisito:** Fase 1 concluída (`.kiro/specs/fase-1-confianca`): Kafka com Avro, Registry com escopo por fonte e modo Shadow, Quality com curadoria, Admin.Web e autenticação por audiência.
- **Classes:** as da Fase 1 (ações, units, BDRs, FIIs, ETFs e CDB). O CDB não tem preço de mercado; preço de modelo é Fase 3.
- **Fora do escopo:** Pricing externo e análises de mercado, estudos e gráficos (Fase 3); derivativos, eventos corporativos e calendário de eventos (última fase do roadmap); prateleira (fora do roadmap por ora); integração real com operações estruturadas, termo ou outros sistemas da corretora (só o contrato e fixtures); download automatizado de arquivos da B3; Data Lake (Fase 4); Streaming Gateway; OpenSearch; Connectors.Host e `raw.*` no Kafka.

## Decisões de partida

Tomadas com o usuário ao abrir a fase. O desenho detalhado está em `design.md`.

1. **Fases 2 e 3 são de enriquecimento.** A Fase 2 entrega a plataforma (padrão de faceta, escopo por faceta, referência pendente, `include=` com autorização) e os enriquecedores de cadastro, preço e produtos relacionados. A Fase 3 usa o mesmo padrão para pricing externo e análises.
2. **Derivativos e eventos corporativos vão para a última fase.** São expansão do cadastro, não enriquecimento.
3. **Controle de preço completo.** Validação por observação, seleção por política, divergência entre fontes e manutenção do último preço bom. Exemplo que guia a fase: preço atual 10,00 e chega 0,00 ou 1000,00; o valor absurdo nunca vira o preço vigente.
4. **Nelogica por arquivo e Kafka, com fixtures sintéticos.** O transporte real é um adaptador novo quando o wrapper confirmar (`06-fonte-nelogica.md`).
5. **Inoa como segunda fonte de preço, em Shadow.** O `lastClosingPrice` do Inoa é validado e comparado, mas nunca vira preço vigente.
6. **Produtos relacionados por interface genérica.** Um contrato só para qualquer produto ligado ao ativo (operação estruturada, BTC, termo e outros). A primeira fonte real é o BTC da B3, de arquivos públicos diários; operações estruturadas entram só pelo contrato, com fixture sintético.
7. **Prateleira sai.** O foco é a base de instrumentos e o enriquecimento útil.

## Requisitos

### 1. Plataforma de enriquecimento

1.1. Toda faceta é registrada no Registry (`FacetDefinition`): nome, versão do schema, dono, forma (série, estado ou vínculos) e audiências autorizadas. Faceta não registrada não é aceita.

1.2. O perfil da fonte ganha alvos por faceta, com o modo Active, Shadow ou Off da Fase 1. O Normalizer descarta o que é Off (com motivo e métrica) e marca o que é Shadow.

1.3. O mapeador de uma fonte pode devolver claims, observações de preço ou eventos de produto relacionado. O Normalizer resolve o instrumento pelos aliases e entrega cada saída ao host dono da faceta.

1.4. Fonte que não cria instrumento e não acha match deixa uma referência pendente (fonte, tipo, identificadores, lote do Landing, prazo). Quando o alias chega, o item é reprocessado a partir do Landing. Expirado o prazo, abre issue `PendingReference` na Quality. Nada é criado.

1.5. A Query API aceita `include=<faceta>` e só devolve a faceta para audiência autorizada na `FacetDefinition`.

1.6. **Critérios de aceite:**
- Faceta sem `FacetDefinition` é rejeitada com motivo; com o registro, chega à consulta.
- Preço da Nelogica para um ticker ainda não cadastrado fica pendente; o Inoa cadastra o ticker; a observação é gravada sem novo envio da Nelogica.
- Referência pendente vencida (com `TimeProvider` fixo) abre issue e não cria instrumento.
- Audiência sem autorização recebe a resposta sem a faceta.

### 2. Enriquecimento cadastral por campo

2.1. Uma fonte além do Inoa pode ser ligada campo a campo para completar o cadastro: Shadow para comparar e, com aprovação, Active com prioridade abaixo do Inoa no `SourceOrder` do campo.

2.2. O exemplo da fase é o CNPJ do emissor de ações (`issuer.cnpj`), que o Inoa não traz nos samples, vindo da Nelogica. Os perfis padrão continuam os da Fase 1; ligar o campo é uma mudança de Registry com aprovação.

2.3. O relatório Shadow da fonte (Fase 1) mostra, por campo, cobertura e divergência, para apoiar a decisão de ligar.

2.4. **Critérios de aceite:**
- Com `issuer.cnpj` da Nelogica em Shadow, o ENBR3F mostra o CNPJ como cobertura no relatório e a consulta não muda.
- Ligado em Active (proposto por um usuário, aprovado por outro), o ENBR3F passa a ter `issuer.cnpj` com outcome Resolved e fonte nelogica, e sai `instrument.updated`.
- Se o Inoa passar a mandar um CNPJ diferente, vence o Inoa (Overruled) ou, sendo o campo Critical, fica Held com conflito, conforme a política.

### 3. Observações de preço

3.1. Cada fonte grava observações: instrumento, tipo (Last, Close), valor, moeda, `AsOf` com fuso, `ReceivedAt`, fonte, base (Market), modo (Active ou Shadow) e status (Valid ou Suspect). Escrita append-only.

3.2. A Nelogica é fonte de preço em Active: o `lastPrice` vira observação Last com `AsOf = updatedAt`. O Normalizer separa preço e cadastro pelo hash cadastral e aplica throttle por instrumento, configurável no Registry.

3.3. O Inoa é fonte de preço em Shadow: `lastClosingPrice` com a data de `lastClosingPriceDateTime` vira observação Close. Nulo, zero ou sentinela não geram observação.

3.4. Validação por observação: valor zero ou negativo, moeda diferente da do instrumento, `AsOf` no futuro, observação velha demais e salto contra o último preço bom acima do limiar da classe marcam a observação como Suspect, com motivo. Suspect fica guardada, nunca vira preço vigente e gera `price.suspect-detected`.

3.5. **Critérios de aceite:**
- Preço vigente do ENBR3F em 10,00; chega 0,00: Suspect (`NonPositive`), vigente continua 10,00.
- Preço vigente em 10,00; chega 1000,00: Suspect (`JumpFromLastGood`), vigente continua 10,00.
- O mesmo payload da Nelogica só com o preço mudado não gera claim cadastral.
- Observação em USD para instrumento em BRL fica Suspect.
- Close do IDKAETF11 no sample (abril de 2026) fica Suspect por defasagem; o CDB não gera observação.

### 4. Preço vigente, fechamento e divergência

4.1. Política de seleção no Registry, por classe e tipo de preço: lista ordenada de fonte e base, com idade máxima. O preço vigente é a primeira observação Active, Valid e dentro da idade, com fonte, base, `AsOf` e marcador de defasagem.

4.2. Sem observação elegível, o último preço bom continua vigente marcado como defasado e, passado o prazo da política, vira indisponível. Nunca fica vigente para sempre.

4.3. Mudança de patamar: quando a fonte prioritária mantém valores Suspect por salto, coerentes entre si, pelo número de observações configurado (ou no fechamento do dia), abre issue `PriceLevelChange`. A curadoria aceita o novo patamar (ele vira o último preço bom) ou mantém o atual. Sem decisão, o preço segue o item 4.2.

4.4. Fechamento do dia: no corte de cada dia de pregão (calendário no Registry), o Pricing grava o Close derivado do último Last Active e Valid da Nelogica, marcado como derivado, e emite `price.eod`.

4.5. Divergência: observações Valid do mesmo instrumento, tipo e data são comparadas. Acima do limiar leve, o vigente é marcado divergente e sai `price.divergence-detected`. Acima do limiar duro entre fontes Active, o último preço bom é mantido (`HoldLastGood`) e abre issue `PriceDivergence`.

4.6. Divergência com fonte Shadow nunca muda o vigente: vai para o relatório Shadow de preço e para métrica, sem issue.

4.7. A curadoria decide `PriceDivergence` e `PriceLevelChange` escolhendo uma observação (com validade opcional) ou mantendo o último bom; o Pricing aplica e emite `price.updated`.

4.8. Mudança do preço vigente sai em `price.updated` no `im.price.v1`, com throttle por instrumento e tipo.

4.9. **Critérios de aceite:**
- Fechamento do ENBR3F pela Nelogica a 10,00 e pelo Inoa (Shadow) a 10,01, abaixo do limiar leve: sem divergência.
- Fechamento da Nelogica a 12,00 e do Inoa a 10,00: divergência Shadow no relatório, vigente inalterado.
- Com o Inoa em Active só no teste e divergência acima do limiar duro: `HoldLastGood`, issue aberta, o curador escolhe a observação da Nelogica e o vigente muda com `price.updated`.
- Nelogica passa a mandar 20,00 de forma consistente sobre um vigente de 10,00: Suspect até o limite, depois issue `PriceLevelChange`; aceito o patamar, o vigente vira 20,00.
- Sem observação nova além da idade máxima, a consulta mostra o preço defasado; além do prazo, indisponível.

### 5. Consulta de preço

5.1. `include=pricing` devolve o preço vigente por tipo com valor, moeda, fonte, base, `AsOf`, defasagem, derivado e marcadores de divergência ou hold.

5.2. `GET /instruments/{id}/prices?type=&from=&to=` devolve a série de preços selecionados (Close por dia) com proveniência. Sem ajuste por evento corporativo nesta fase.

5.3. O preço vigente fica em cache (ElastiCache Redis), com o banco como fonte de verdade.

5.4. **Critério de aceite:** `include=pricing` do ENBR3F traz Last e Close com fonte nelogica, base Market e `AsOf`; com o Redis fora, a resposta vem do banco.

### 6. Produtos relacionados

6.1. Contrato genérico de entrada para qualquer produto ligado a um ou mais instrumentos: sistema, tipo de produto, id do produto, estado (aberto, alterado, fechado), pernas (instrumento e papel), atributos e quando ocorreu; e um snapshot por sistema e tipo, que fecha os produtos ausentes. Cada tipo de produto é registrado no Registry com o schema dos atributos.

6.2. O host de produtos relacionados guarda só o vínculo e os atributos de resumo, nunca o produto inteiro. Ignora evento mais antigo que o já aplicado, emite `facet.related-products.updated` por instrumento e nunca chama o sistema de origem.

6.3. **BTC da B3 (primeira fonte real).** Os arquivos públicos diários "Empréstimos de Ativos – Posição em Aberto" e "Empréstimos de Ativos – Empréstimos Registrados" (CSV, D-1, publicados na abertura) entram por pasta de entrada. A posição em aberto é o snapshot do tipo `SecuritiesLending`: cada ticker com posição vira um produto ativo com saldo em quantidade, preço médio e saldo em R$ por mercado. Os empréstimos registrados acrescentam ao produto o resumo do pregão: contratos, quantidade, valor e taxas mínima, média ponderada e máxima de doador e tomador, por mercado. O instrumento é resolvido por ticker e ISIN; sem match, referência pendente.

6.4. **Operações estruturadas (pelo contrato).** Sem integração real: um fixture sintético de operação estruturada com o ENBR3 como perna prova o vínculo aberto e fechado, no mesmo contrato que um sistema real usará.

6.5. A Query API aceita `include=relatedProducts`, com filtro opcional por tipo (`relatedProducts.type=SecuritiesLending`), e devolve os produtos ativos agrupados por tipo.

6.6. **Critérios de aceite:**
- Arquivo de posição em aberto (fixture no leiaute do glossário da B3) com ENBR3: `include=relatedProducts` traz `SecuritiesLending` ativo com os saldos por mercado e a data do pregão.
- Arquivo de empréstimos registrados do mesmo dia acrescenta as taxas de doador e tomador ao mesmo produto.
- Arquivo do dia seguinte sem um ticker antes presente fecha o produto daquele ticker.
- Ticker do arquivo que não existe no cadastro fica pendente e é vinculado quando o Inoa o cadastra.
- Operação estruturada sintética aberta com ENBR3 aparece no `include`; fechada, sai dos ativos e sai `facet.related-products.updated`.

### 7. Admin.Web

7.1. A fila de curadoria mostra as categorias novas (`PriceDivergence`, `PriceLevelChange`, `PendingReference`). O detalhe de preço lista as observações em disputa e permite escolher uma ou manter o último bom.

7.2. O relatório Shadow da fonte mostra também cobertura por campo e as divergências de preço.

7.3. Tela do calendário de pregão: dias sem pregão por ano, com proposta e aprovação.

7.4. **Critério de aceite:** pela Admin.Web, um curador decide a divergência do critério 4.9 e o preço aparece na Query API.

### 8. Observabilidade

8.1. Métricas: observações por fonte e modo, Suspect por motivo, preços defasados e indisponíveis, divergências leves e duras, `HoldLastGood` ativos, mudanças de patamar abertas, referências pendentes (quantidade e idade), produtos relacionados por tipo e idade do último arquivo de BTC.

8.2. Painéis e alertas em `ops/grafana/`: preço indisponível acima de um limiar, divergência dura, fechamento do dia não gravado, pendências expirando, arquivo de BTC não recebido no dia de pregão.

8.3. **Critério de aceite:** com o compose, um fixture da Nelogica gera trace até o `price.updated` e as métricas de preço aparecem no Grafana local.

### 9. Critérios de saída da fase

- Preço vigente consultável com fonte, base, `AsOf` e defasagem; valor absurdo nunca vira vigente; divergência dura e mudança de patamar têm dono na curadoria.
- Um campo cadastral ligado de uma segunda fonte por Registry, com Shadow antes e aprovação, sem deploy.
- `include=relatedProducts` com o BTC da B3 a partir dos arquivos públicos e operação estruturada pelo contrato genérico.
- Uma faceta nova entra registrando a `FacetDefinition` e escrevendo um mapeador, sem mudar o núcleo.
- `docker compose up` sobe o ambiente da Fase 2 (Pricing, RelatedProducts, Redis) e o roteiro do README exercita preço, curadoria de preço, campo cadastral ligado e produtos relacionados.
- Testes das regras novas (validação, seleção, divergência, mudança de patamar, fechamento, referência pendente, vínculos e snapshot) verdes.

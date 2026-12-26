# Fonte Inoa

## Avaliação por classe

O Inoa é bem mais completo que a Nelogica para cadastro, e traz o que faltava nos derivativos (strike, put ou call, estilo, underlying). Os exemplos também mostram problemas que o desenho precisa tratar.

| Classe | O que traz de útil | Problemas nos exemplos |
| --- | --- | --- |
| Ações | `securityID`, `isin`, `cfiCode`, `sectorCode`, `governanceIndicator`, `specification`, `issuerCode` | Sem CNPJ. Lote 0 (desconhecido). ENBR3F é a linha fracionária e divide o ISIN com ENBR3. Preço sem confiança. |
| Futuros | `asset`, `seriesCode`, `contractMultiplier`, `settlementType`, `assetDelivery`, `underlying*` | O emissor é o nome do produto, não uma empresa. O underlying de WINV28 é outro futuro (INDV28). lastPrice 5 não faz sentido para um índice. |
| Opções | `strikePrice`, `putOrCall`, `exerciseStyle`, `lastDayToOpenPosition`, `premiumUpfrontIndicator`, `underlyingSecId` | underlyingSymbol nulo: o vínculo só existe por securityID, que pode apontar para algo ainda não carregado. lastPrice 11 e lastAvgPrice 25,454 são incoerentes. |
| Exercícios de opção | Evento técnico ligado a uma opção binária de WDO, com underlying WDOQ26. | putOrCall diz Put, mas o símbolo traz C (a verificar). Sem ISIN e sem preço. Deve ficar fora da visão padrão. |
| Fundos | Esquema rico: taxas, cotização de aplicação e de resgate, mínimos, classificações CVM 175 e ANBIMA, gestor, administrador, custodiante. | Exemplo quase vazio, com aprovação Rejected e isPublic falso. O CNPJ não passa nos dígitos verificadores (o primeiro deveria ser 8), então parece registro de teste. O lastEditor traz e-mail de pessoa. |
| Renda fixa (Debts) | Esquema rico: indexador, taxa, cupom, amortização, devedor, agente fiduciário, isenções, códigos CETIP e SELIC. | O exemplo é o ETF IDKAETF11: cfiCode de fundo, categoria Debt e mercado Termo, emissão e vencimento em 2050-08-15 e preço de abril. Quase todos os campos de dívida são nulos. |

## Achados que mudam o desenho

1. **ISIN não identifica uma linha negociável.** O modelo ganhou Security (papel) e Instrument (ticker em um segmento). O match nunca usa o ISIN sozinho.
2. **B3_SECURITY_ID** (securityID com securityIdIssuerCode BVMF) é a chave mais confiável para instrumentos da B3. Vira o primeiro passo do match.
3. **Origem comum.** O campo origin mostra o arquivo BVBG.028 da B3. Se a Nelogica também deriva da B3, uma não corrobora a outra. Por isso Source ganhou UpstreamOrigin.
4. **Derivativos têm produto, não emissor.** Asset guarda WIN, WDO, CPM. Issuer fica só para pessoas jurídicas.
5. **Underlying é uma referência pendente.** Se o alvo ainda não foi carregado, a referência espera e é resolvida quando ele chegar. Nunca bloqueia o instrumento. O alvo pode ser outro derivativo.
6. **A categoria da fonte não basta.** instrumentCategory diz Debt para um ETF. O Kind vem de regras que combinam cfiCode, consolidatedAssetCode e a categoria. Se discordarem, o item não vira instrumento (decisão 2).
7. **Sentinelas em várias formas:** Unset, 0, null, 9999-12-31, 2999-12-31, 1753-01-01. Use as flags hasIssueDate e hasMaturityDate. Data de emissão no futuro é falha de validação.
8. **Preço no payload cadastral não é confiável.** Não vira observação de preço. O preço vem das fontes do tipo `pricing`.
9. **Campos que mudam todo dia ficam fora do hash cadastral:** `lastPrice`, `lastAvgPrice`, `lastPriceDateTime`, `lastClosingPrice`, `lastClosingPriceDateTime`, `lastAdjustedPrice`, `previousAdjustedPrice`, `*DaysUntilMaturity`, `daysToSettlement`, `reportDate`, `origin`, `lastUpdateTime`. Os dias até o vencimento nós calculamos.
10. **Datas de calendário.** Vêm como 2028-10-18T00:00:00Z. Converter para DateOnly sem aplicar fuso; senão o vencimento recua um dia no horário de Brasília.
11. **Texto com preenchimento de espaços** (ENERGIAS BR ON NM). Normalizar. O campo specification fornece classe e segmento.
12. **Dados pessoais.** Não mapear author nem lastEditor.
13. **Prateleira.** Pela leitura da equipe, isPublic indica se o instrumento está visível na prateleira (oferta). Por isso o CDB, o ETF e os fundos de exemplo vêm falsos sem estarem errados. É um estado comercial, não um dado do instrumento: vira a faceta Shelf (isPublic, isPublishable, adminApprovalStatus), consumida com include=shelf e filtrável, e o cadastro continua com todos os instrumentos. O significado de isPublishable e de adminApprovalStatus ainda é hipótese minha.

## Campos a mapear primeiro

| Grupo | Campos |
| --- | --- |
| Comum | `symbol`, `isin`, `securityID`, `cfiCode`, `exchange`, `activationStatus`, `description`, `issuerCode`, `issuerName`, `issuerTaxPayerCode`, `unitOrCurrency`, `segment`, `marketClassification`, `issueDate`, `maturityDate` |
| Ações | `sectorCode`, `governanceIndicator`, `specification`, `tradingRoundLot`, `pxDivisor` |
| Futuros | `asset`, `seriesCode`, `contractMultiplier`, `settlementType`, `assetDelivery`, `underlyingSecId`, `underlyingSymbol`, `securityValidityDate` |
| Opções | `strikePrice`, `putOrCall`, `exerciseStyle`, `lastDayToOpenPosition`, `premiumUpfrontIndicator`, `contractMultiplier`, `underlyingSecId` |
| Fundos | `legalId`, `cvm175Category`, `anbimaClassification`, `taxClassification`, `adminFee`, `performanceFee`, `subscriptionQuotationDays`, `redemptionQuotationDays`, `redemptionSettlementDays`, `minInitialSubscription`, `managerName`, `administratorName`, `custodianName` |
| Renda fixa | `cetipCode`, `selicCode`, `type`, `indexName`, `interestRateAsIndexPercentage`, `interestRate`, `accrualType`, `accrualDayCount`, `nominalValue`, `isTradable`, `earlyTerminationCondition`, `isBankIssued`, `isConfirmed`, `flags de isenção` (CDB confirmado). Debêntures e Tesouro, quando houver payload: `couponFrequency`, `amortizationType`, `isCallable`, `debtorTaxPayerCode`, `rating` |

O resto fica no Landing e pode ser mapeado depois, reprocessando o histórico. Para fundos, a cotização de aplicação e a de resgate são campos separados; o modelo tinha só um.

## Prioridade sugerida entre Inoa e Nelogica

| Campo | Fonte primária | Observação |
| --- | --- | --- |
| Cadastro, identificadores, classe, setor, termos de derivativos | Inoa | Fonte única de cadastro. A Nelogica fica só com market data. |
| CNPJ do emissor de ações | Inoa; Nelogica opcional | O exemplo do Inoa veio sem CNPJ. Se faltar, liga-se o campo da Nelogica no escopo da fonte (Shadow para comparar, depois Active). |
| Lote e tick | Inoa; regra por segmento ou Nelogica | O Inoa traz lote 0. Opções: regra configurável por segmento (padrão 100, fracionário 1, a validar) ou ligar o campo da Nelogica. |
| Preço | Fontes do tipo `pricing`, por política | Preço do Inoa fica de fora. Seleção: `08-preco-e-fontes.md`. |
| Status | Inoa | Fonte única. Mudanças de status seguem as regras de Held (ex.: voltar de Delisted). |

## Renda fixa: o CDB

Payload real de um CDB bancário (CDBR260086U): 103,5% do CDI, emitido em 28/10/2026 com vencimento em 29/01/2027.

| Campos | Destino | Tratamento |
| --- | --- | --- |
| `cetipCode`, `codeInClearing`, `symbol` | Identificador `CETIP_CODE` | Os três são iguais. Sem ISIN nem securityID, o código CETIP é a chave. |
| `type`, `bondTypeName`, `asset`, `ipnCategory` | Kind CDB, extensão fixedIncome | Os quatro concordam (CDB, CDB, CDB, BankCd), então a regra de Kind confere. |
| `indexName`, `interestRateAsIndexPercentage`, `interestRate` | indexer CDI, indexPercent 103,5, fixedRate ausente | 103,5 é percentual do CDI. O interestDetail (103.5% CDI) é só conferência, não fonte. |
| `accrualType`, `accrualDayCount` | Juros compostos em dias úteis | Base padrão 252 para dias úteis, configurável por tipo e por instrumento. Dias corridos exigem base explícita (360 ou 365). |
| `issueDate`, `maturityDate`, `nominalValue` | Emissão, vencimento e valor nominal (1000) | Critical e ImmutableAfterIssue. |
| `isTradable`, `earlyTerminationCondition` | Não negociável; sem resgate antecipado (No) | Mapear como estão. |
| `interestPeriodicity`, `amortizationPeriodicity`, `hasCoupons`, `isCallable` | Desconhecido | Unset e nulo significam desconhecido, nunca ausência. A regra por tipo (CDB paga no vencimento) vira um claim de uma fonte rule:type-default, com a menor prioridade e rastreável. |
| `issuerTaxPayerCode`, `issuerCode`, `issuerName` | Emissor: CNPJ 05000005000138, RIOBM | O CNPJ chega sem o zero à esquerda em issuerTaxPayerCode (13 dígitos). Completar para 14 antes de validar; assim os dígitos conferem. O issuerCode traz o CNPJ completo. |
| `issuerCountryIsoCode` | País do emissor | Aqui vem BR e no ETF vinha BRA. Normalizado para ISO 3166 alfa-2: BRA vira BR. |
| `isBankIssued`, `isNaturalPersonIncomeTaxExempt`, `isLegalEntityIncomeTaxExempt`, `isNaturalPersonIofExempt`, `isLegalEntityIofExempt` | `taxExemptions` (quatro flags) | Todas falsas: sem isenção. Guardar as flags em vez de um regime único. |
| `isConfirmed` | `fixedIncome.isConfirmed` | Significado a confirmar. Na Fase 0 é mapeado como está e não segura a publicação. Se falso indicar registro não confirmado, passa a segurar. |
| `market` | — | Vem nulo nesta classe. O mapeador tolera. |
| `exchange`, `origin` | Venue CETP; UpstreamOrigin CETIP | Origem diferente da B3 (arquivo BVBG.028) das ações e derivativos. |

```
fixedIncome.type = CDB
fixedIncome.indexer = CDI
fixedIncome.indexPercent = 103.5
fixedIncome.accrual = Compound, BusinessDays
fixedIncome.issueDate = 2026-10-28
fixedIncome.maturityDate = 2027-01-29
fixedIncome.nominalValue = 1000
fixedIncome.isTradable = false
fixedIncome.taxExemptions = nenhuma
issuer.cnpj = 05000005000138
identifiers.CETIP_CODE = CDBR260086U
```

## Renda fixa: classe, identidade e taxa

Fase 2.4, com as amostras de `samples/inoa/2026-12-24/debts.json` (certificação).

Em `Debt`, a classe sai do `type`, e o `ipnCategory` só confere:

| `type` | Kind | `fixedIncome.type` | `ipnCategory` esperado |
| --- | --- | --- | --- |
| `CDB` | CDB | CDB | `BankCd` |
| `LF` | LF | LF | `FinancialBill` |
| `LCI`, `LCA`, `LCD` | LCI, LCA, LCD | igual ao Kind | — |
| `CRI` | CRI | CRI | `RealStateReceivableCertificates` (grafia do Inoa) |
| `CRA` | CRA | CRA | `AgribusinessReceivableCertificates` |
| `DEB` | Debenture | Debenture | — |
| `Lft` | GovernmentBond | LFT | `Bonds` |
| `NtnB` | GovernmentBond | NTN-B | `Bonds` |

1. **Fundo ou ETF que chega como `Debt`** é reconhecido antes, pelo `cfiCode` ou pelo `consolidatedAssetCode`.
2. **Recusado:** `Debt` sem `type` ou com `type` fora da tabela. É o caso das linhas de renda fixa na B3 (ex.: `AGXY-DCA34L`). O bruto fica no Landing para reprocessar.
3. **Quarentena:** `ipnCategory` que pertence a outro `type`. Valor fora da tabela (`Undefined`, por exemplo) não contradiz.
4. **Identidade do Tesouro:** `selicCode` e `maturityDate` formam o alias `SELIC_CODE` (`760199@20261201`). Com `exchange` SELC, `codeInClearing` repete o código SELIC e não vira `CETIP_CODE`.
5. **Taxa:** índice mais spread usa `indexPercent` e `fixedRate` (CDI + 1,3: 100 e 1,3). Em PRE, o percentual não vira claim, mesmo que a fonte mande 100. NTN-B e LFT vêm sem índice nas amostras, e ele não é deduzido.
6. **ISIN:** o de título público nas amostras tem dígito verificador inválido e não vira alias, pela regra geral de ISIN.

## O que muda no desenho

1. **Preço de renda fixa é cálculo de curva, não cotação.** O PU de um CDB a 103,5% do CDI é o valor nominal vezes o fator acumulado do CDI, com o percentual aplicado, desde a emissão. Esse cálculo fica no Pricing externo, que publica o PU por Kafka como preço de modelo. O Instrument Manager não precisa do motor de curva nem das séries dos indexadores. A Nelogica não cobre balcão.
2. **Termos de renda fixa são imutáveis após a emissão.** Qualquer mudança em taxa, indexador, vencimento ou valor nominal vai para Held. É o atributo Mutability da política.
3. **Fonte única para renda fixa.** Sem corroboração, a defesa são as validações: vencimento depois da emissão, valor nominal positivo, percentual dentro de uma faixa configurável, CNPJ válido, indexador conhecido (desconhecido vai para quarentena).
4. **A taxa é estruturada.** indexer, indexPercent e fixedRate cobrem pré-fixado, percentual do CDI, CDI mais spread e IPCA mais taxa.

## Decisões da Fase 0

O que a implementação da Fase 0 fixou. O código de referência é o `InoaMapper` e o `CandidateProcessor`.

1. **Escopo.** Desde a Fase 1, o perfil versionado da fonte decide por classe e prefixo de caminho o modo Active, Shadow ou Off. O perfil padrão do Inoa mantém Equity, Unit, BDR, FII, ETF e as classes de renda fixa em Active; classes como Fund ficam Off e são descartadas pelo Normalizer com motivo e métrica. Derivativos (instrumentCategory Option, Future ou Forward, ou cfiCode começando com O ou F; o termo de ação traz o cfiCode da ação, então só a categoria o distingue) continuam sem mapeamento, com motivo, até que a classe seja implementada. O bruto permanece no Landing para reprocessamento quando o perfil ou o mapeamento mudar.
2. **Kind não resolvido.** Quando o `KindResolver` não chega a um Kind, o item é recusado, e o motivo vai para o log e para o resumo do lote. Só a contradição entre `type` e `ipnCategory` em `Debt` abre quarentena (ver "Renda fixa: classe, identidade e taxa"). A discordância entre `cfiCode`, `consolidatedAssetCode` e categoria nas outras classes ainda não abre.
3. **Unit e BDR.** A classe sai primeiro do `specification` (ON; PN, PNA e PNB; UNIT; BDR). Sem ele, do sufixo do ticker, sem o F do fracionário: 11 é Unit, 32 a 36 e 39 são BDR, 3 é ON e 4 é PN.
4. **Emissão no futuro.** O claim de data de emissão não é emitido e o campo fica desconhecido. Assim o valor duvidoso não chega ao Master.
5. **Indexador.** Só PRE, CDI, IPCA e SELIC viram claim; `Prefixed` e `PREFIXADO` são PRE. Indexador desconhecido fica sem claim; a quarentena por indexador desconhecido ainda não existe.
6. **Accrual.** `fixedIncome.accrual` guarda capitalização (Compound ou Simple) e contagem (BusinessDays ou CalendarDays). Dias úteis gravam base 252 e `Actual360`, dias corridos com base 360. `CalendarDays` fica sem base até ela vir explícita.
7. **Isenções.** `fixedIncome.taxExemptions` guarda quatro flags (`pfIncome`, `pjIncome`, `pfIof`, `pjIof`). Se o payload traz ao menos uma, as ausentes valem falso. Se não traz nenhuma, não há claim.
8. **Emissor de fundo listado.** No ETF e no FII o CNPJ e o nome vão para `fund.cnpj` e `fund.name`, porque o emissor é o próprio fundo. Em ações e renda fixa vão para `issuer.cnpj` e `issuer.name`.
9. **Ticker de balcão.** O IDKAETF11 chega com exchange CETP e vira TICKER com venue CETP.
10. **Reprocessamento.** O comando `reproject` relê o lote do Landing e usa a data do lote como o "hoje" do mapeador. A regra de emissão no futuro dá o mesmo resultado no replay, e rodar de novo não cria campo consolidado nem evento.
11. **Formato de entrada.** O mapeador recebe um instrumento (objeto) ou uma lista de instrumentos, seja qual for o transporte. O envelope de consulta da API do Inoa (`request`, `response`, `summary`) não faz parte do contrato: se a integração for por API, o adaptador entrega só os itens de `response`.
12. **Linhas repetidas.** O Inoa mantém as linhas antigas de um ticker, todas com `activationStatus` `Active` (seis PETR4 e duas IDKAETF11 na amostra de 24/12/2026). A linha vigente sai de `reportDate` (último dia em que a bolsa a relatou) e `tradingStartDate`, pela regra do `03-identidade.md`, ajuste 13. As outras aparecem no resumo do lote com o motivo `SupersededLine`. O `distributionNumber` não serve para escolher: repete entre linhas.

## Para confirmar

1. Fluxo de juros e amortização de debênture, CRI, CRA e Tesouro, e o `type` dos títulos sem amostra (LTN, NTN-F, NTN-C). As amostras de balcão e de LFT e NTN-B já estão cobertas.
2. A unidade de interestRate (percentual ao ano?). A base padrão é 252 dias úteis, configurável por tipo e por instrumento. `Actual360` traz a base; `CalendarDays`, não.
3. O formato dos eventos que o Pricing externo publica no Kafka (identificador do instrumento, tipo de preço e execução de origem).
4. O que significam isPublishable e adminApprovalStatus (isPublic é a visibilidade na prateleira), e quais valores existem.
5. Valores possíveis de activationStatus e instrumentCategory, e o significado de isRemoved.
6. Como o Inoa entrega: API, arquivo ou evento; e com que frequência.
7. Se em produção as linhas antigas também vêm como `Active`, se `reportDate` é o último dia no arquivo da B3 e se o `securityID` muda a cada `distributionNumber`, como a amostra sugere.

# Modelo

## Princípios

Cada fonte grava **claims**: campo, valor, fonte e quando observou. O registro consolidado é a projeção da survivorship sobre os claims, então todo valor é explicável e recalculável. Dois relógios em tudo: `ValidFrom/ValidTo` (quando vale no mercado) e `RecordedAt` (quando o sistema soube).

## Núcleo, comum a todas as classes

| Entidade | Campos | Observação |
| --- | --- | --- |
| Instrument | `InstrumentId (UUID v7)`, `Kind`, `Subtype`, `Status`, `Name`, `Currency`, `SecurityId?`, `IssuerId?`, `AssetId?`, `UnderlyingRef?` | Uma linha negociável: um ticker em um segmento de mercado. Kind escolhe a extensão. Lote e tick pertencem a ela. |
| Security | `SecurityId`, `Isin`, `ShareClass`, `IssuerId` | O papel em si. ENBR3 e ENBR3F são dois Instruments do mesmo Security (mesmo ISIN). |
| Asset (produto) | `AssetId`, `Code (WIN, WDO, CPM)`, `Name` | Família de contratos de derivativos. Nos derivativos, o Issuer legal não existe. |
| SourceScope | `SourceId`, `Target (faceta, caminho, classe)`, `Mode (Active, Shadow, Off)`, `Overrides (prioridade, MaxAge, tolerância)` | Onde cada fonte pode impactar. Configurado no Registry. Na Fase 1 é o `SourceProfile` (alvos por classe e prefixo de caminho, modo, `CanCreateInstruments` e SLA de frescor); prioridade, MaxAge e tolerância ficam no `FieldPolicySet`. Alvo por faceta entra na Fase 2. |
| Instrument_Aliases | `AliasId`, `InstrumentId`, `IdType`, `IdValue`, `SourceSystem`, `ValidFrom/To` | De/para entre fontes: qualquer código externo resolve para o mesmo InstrumentId. Veja a aba Identidade. |
| Issuer | `IssuerId`, `LegalName`, `Cnpj`, `Sector`, `Country` | Compartilhado entre instrumentos do mesmo emissor. |
| Claim | `InstrumentId`, `Path`, `Value`, `SourceId`, `ObservedAt`, `RecordedAt`, `Confidence` | Uma linha por fonte e campo. Nunca é sobrescrita. |
| ResolvedField | `InstrumentId`, `Path`, `Value`, `WinningClaimId`, `ValidFrom/To`, `RecordedAt` | Resultado da survivorship. É o histórico bitemporal do registro consolidado. |
| Source, SourcePolicy | `SourceId`, `Transport`, `Format`, `UpstreamOrigin`; por campo: `Path`, `SourceOrder`, `MaxAge` | Fontes com o mesmo UpstreamOrigin (ex.: B3) não contam como corroboração independente. |
| CorporateAction | `ActionId`, `InstrumentId`, `Type`, `ExDate`, `PayDate`, `Ratio/Amount` | Gera claims de ajuste com ValidFrom na data ex. |

## Extensões por classe de ativo

JSON tipado e versionado por Kind. Cada campo vira um claim com caminho, por exemplo `fixedIncome.maturity`.

| Classe | Campos | Observação |
| --- | --- | --- |
| Renda variável | `shareClass (ON, PN, UNIT, BDR)`, `lotSize`, `tickSize`, `market (MIC)`, `sector` | Opções entram como derivativo: `optionType`, `style`, `strike`, `expiry`, `multiplier`, `underlyingId`. |
| Renda fixa | `type (CDB, LCI, LCA, debênture, CRI, CRA, Tesouro, LF)`, `isBankIssued`, `indexer (PRE, CDI, IPCA, SELIC)`, `indexPercent`, `fixedRate`, `accrual (compounding, dayCount, base padrão 252)`, `issueDate`, `maturity`, `nominalValue`, `isTradable`, `earlyTermination`, `coupons[]`, `amortization[]`, `callable`, `rating`, `liquidityDays`, `taxExemptions (pfIncome, pjIncome, pfIof, pjIof)` | A taxa é indexer + indexPercent + fixedRate (ex.: 103,5% do CDI). Sem cupom nem amortização, paga no vencimento. Cronogramas são listas de data e valor. |
| Fundos | `cnpj`, `category (RF, multimercado, ações, FII, ETF, FIDC)`, `cvmClass/subclass`, `manager`, `administrator`, `custodian`, `quotaConversion (D+n)`, `settlement (D+n)`, `minInitial`, `fees`, `benchmark` | FII e ETF negociados em bolsa são fundos com um identificador TICKER a mais. Um instrumento só, sem duplicar. |

## Facetas

| Faceta | Campos | Observação |
| --- | --- | --- |
| PriceObservation | `InstrumentId`, `PriceType (Open, High, Low, Last, Close, Theoretical, PU, Quota)`, `Value`, `Currency`, `AsOf (com fuso)`, `ReceivedAt`, `SourceId`, `Basis (Market, Model)`, `RunId`, `Status (Valid, Suspect)` | Uma linha por fonte. AsOf e ReceivedAt deixam a defasagem explícita. RunId identifica a execução do modelo. |
| SelectedPrice | `InstrumentId`, `PriceType`, `Value`, `AsOf`, `SourceId`, `Basis`, `Stale` | O preço vigente escolhido pela política de seleção. Derivado e recalculável. |
| AnalyticsFacet | `InstrumentId`, `Name`, `Version`, `Payload`, `AsOf` | Uma linha por enriquecedor e versão. |
| RelatedProduct | `System`, `ProductType`, `ProductId`, `State`, `Legs[] (InstrumentId, Role)`, `Attributes`, `AsOf` | Só referência e resumo. O detalhe fica no sistema de origem. Tipos registrados no Registry (ex.: `StructuredOperation`, `SecuritiesLending`). Substitui o StrategyLink. |
| ShelfFacet | `InstrumentId`, `OnShelf (isPublic)`, `Publishable (isPublishable)`, `Approval (adminApprovalStatus)`, `SourceId` | Estado comercial, vindo do Inoa. Consumido com include=shelf. |

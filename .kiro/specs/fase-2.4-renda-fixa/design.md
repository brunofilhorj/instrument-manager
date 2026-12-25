# Design — Fase 2.4 (renda fixa: balcão e Tesouro)

Fonte de verdade: `docs/spec/02-modelo.md`, `03-identidade.md` e `07-fonte-inoa.md`. Aqui só o que muda.

## Decisões

1. **Uma classe por produto.** `InstrumentKind` ganha `LF`, `LCI`, `LCA`, `LCD`, `CRI`, `CRA`, `Debenture` e `GovernmentBond`. A classe já é o produto (`CDB`, `ETF`, `FII`) e é por ela que filtro, política e escopo trabalham. Descartado: uma classe `FixedIncome` com o produto em `fixedIncome.type`, que exigiria filtro, política e escopo por tipo.
2. **Família em um lugar só.** `InstrumentKinds.IsFixedIncome(kind)` no Domain. Substitui as comparações com `CDB` em `FixedIncomeExtension.BelongsTo` e no `InoaMapper` (extensão, datas e emissor).
3. **`KindResolver` recebe `type` e `ipnCategory`.** `Debt` sai da tabela de categorias. Ordem em `Debt`: sinal de fundo (como hoje); depois `type`; depois a conferência com `ipnCategory`.

   | `type` | Classe | `fixedIncome.type` | `ipnCategory` esperado |
   | --- | --- | --- | --- |
   | `CDB` | CDB | CDB | `BankCd` |
   | `LF` | LF | LF | `FinancialBill` |
   | `LCI` | LCI | LCI | — |
   | `LCA` | LCA | LCA | — |
   | `LCD` | LCD | LCD | — |
   | `CRI` | CRI | CRI | `RealStateReceivableCertificates` (grafia do Inoa) |
   | `CRA` | CRA | CRA | `AgribusinessReceivableCertificates` |
   | `DEB` | Debenture | Debenture | — |
   | `Lft` | GovernmentBond | LFT | `Bonds` |
   | `NtnB` | GovernmentBond | NTN-B | `Bonds` |

   Há contradição quando o `ipnCategory` recebido é o esperado de outro `type`, ou quando o `type` tem um esperado e chega outro valor conhecido. Valor fora da tabela não contradiz.
4. **Três saídas.** `KindResolution` passa a separar classe resolvida, classe sem suporte (`MappingDiscard.Unmapped`) e contradição (`MappingDiscard.Quarantined`). A discordância entre CFI, `consolidatedAssetCode` e categoria nas outras classes continua como hoje.
5. **Alias SELIC composto.** `SELIC_CODE` guarda `código@AAAAMMDD` (ex.: `760199@20261201`), o mesmo padrão do símbolo do Inoa. A composição fica em uma função do Domain, usada por qualquer fonte. O índice único global e a cascata não mudam. Descartado: unicidade configurável por tipo de alias, que mexeria no índice, na cascata e no cache para atender um só tipo.
6. **`codeInClearing` só substitui `cetipCode` fora do SELIC.** Com `exchange` SELC, ele é o código SELIC. Sem essa regra, as duas NTN-B continuariam a casar, pelo `CETIP_CODE` 760199.
7. **Tipos do Domain.** `FixedIncomeType` troca `Tesouro` por `LFT` e `NTN-B` e ganha `LCD`.
8. **Política.** As classes novas entram em `kinds` do grupo `FixedIncome` de `field-policy.v1.json`.
9. **Escopo.** `RegistryDefaults.PhaseKinds` inclui as classes novas. A Nelogica usa a mesma lista, mas o mapeador dela não produz renda fixa.

## Contrato e banco

- **Avro:** nenhum schema muda. `kind` já é texto.
- **Banco:** `ck_instrument_kind` é gerada do enum, então a `V001` de identidade muda. É preciso zerar os volumes, o que também recarrega a semente do Registry.

## Testes

- **Domain:** tabela da decisão 3, contradições, `type` ausente e desconhecido; código SELIC composto; cascata das classes novas.
- **Sources:** `InoaMapper` com `debts.json`, item a item; LCI sintética.
- **Integration:** as duas NTN-B nas duas ordens e com reenvio; `Held` em taxa de debênture emitida; filtro `kind`.
- **Admin.Web:** a lista de classes aceita as novas. Um teste compara a lista com o enum, para não divergirem de novo.

## Riscos

- **Fonte que cite o Tesouro só pelo código SELIC** não casa: precisa informar também o vencimento ou o ISIN. É intencional, porque o código sozinho é ambíguo.
- **`type` novo do Inoa** é recusado até entrar na tabela. O resumo do lote mostra o motivo e a contagem.

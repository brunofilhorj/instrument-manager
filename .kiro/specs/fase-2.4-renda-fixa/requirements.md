# Fase 2.4 — Renda fixa: balcão e Tesouro

## Visão geral

- **O quê:** cadastrar LF, LCI, LCA, LCD, CRI, CRA, debêntures de balcão e títulos públicos (LFT e NTN-B) vindos do Inoa, cada um na sua classe.
- **Por quê:** hoje todo item `Debt` sem sinal de fundo vira `CDB`. Uma debênture ou uma NTN-B entraria ativa com a classe errada, sem aviso. Além disso, duas NTN-B com o mesmo código SELIC viram um só instrumento.
- **Pré-requisito:** Fase 2.1 concluída. Não depende da 2.2 nem da 2.3.
- **Origem:** antecipa parte da renda fixa ampliada, que estava na Fase 3.
- **Fora do escopo:**
  - linhas de renda fixa na B3 (ex.: `AGXY-DCA34`, `L`, `L0`, `L1`, `B0`), que vêm sem `type` e sem taxa;
  - outros títulos públicos (LTN, NTN-F, NTN-C), sem payload;
  - fluxo de juros e amortização, devedor, agente fiduciário e incentivo fiscal da debênture;
  - identidade de linhas de ETF e de ação com o mesmo ticker;
  - termo, opções, futuros e fundos.

## Requisitos

### 1. Classe

1.1. Cada produto tem a sua classe: `CDB`, `LF`, `LCI`, `LCA`, `LCD`, `CRI`, `CRA`, `Debenture` e `GovernmentBond`. LFT e NTN-B são `GovernmentBond`, e `fixedIncome.type` diz qual é.

1.2. Em `Debt`, a classe sai do `type`. A categoria sozinha nunca define a classe.

1.3. `ipnCategory` só confere. Se contradisser o `type`, o item vai para a quarentena, e não vira instrumento. `Undefined`, `Unset` ou ausente não contradiz.

1.4. `Debt` sem `type` ou com `type` desconhecido é recusado, com o valor recebido no motivo. O bruto fica no Landing para reprocessar.

1.5. ETF e fundo que chegam como `Debt` continuam reconhecidos pelos sinais de fundo, como hoje.

1.6. **Critérios de aceite**, com `samples/inoa/2026-12-24/debts.json`:
- as 11 linhas de balcão e Tesouro recebem a classe do produto;
- as 5 linhas `AGXY-*` são recusadas com motivo;
- as 2 linhas do IDKAETF11 continuam `ETF`;
- `type` LF com `ipnCategory` BankCd vai para a quarentena;
- o CDB da Fase 0 dá o mesmo resultado de antes.

### 2. Identidade do Tesouro

2.1. O código SELIC só identifica o título junto com o vencimento.

2.2. `codeInClearing` de título custodiado no SELIC não vira `CETIP_CODE`.

2.3. Título público sem vencimento não ganha alias SELIC.

2.4. **Critérios de aceite:**
- as duas NTN-B de código 760199, com vencimentos 2026-12-01 e 2026-12-03, criam dois instrumentos, em qualquer ordem e em lotes separados;
- reenviar qualquer uma delas não cria instrumento nem abre quarentena.

### 3. Taxa

3.1. `Prefixed` e `PREFIXADO` são o indexador `PRE`.

3.2. Em título prefixado, o percentual do índice não se aplica e não vira claim.

3.3. Índice mais spread usa `indexPercent` e `fixedRate` (CDI + 1,3: 100 e 1,3), como já define `docs/spec/07-fonte-inoa.md`.

3.4. `Actual360` é contagem em dias corridos com base 360.

3.5. Indexador ausente ou desconhecido fica sem claim. O sistema não deduz IPCA para NTN-B nem SELIC para LFT.

3.6. **Critérios de aceite:** `BNWT81` sai com `PRE`, taxa 1 e base 360; `ADAG12` com `PRE`, 15,01 e sem percentual; `LF0026004SG` com `CDI`, 100 e 1,3; `26L00001427` com `CDI` e 112,21.

### 4. Política, escopo e consulta

4.1. As classes novas seguem as mesmas regras de campo crítico, grupo de taxa e imutabilidade do CDB.

4.2. As classes novas ficam `Active` no perfil padrão do Inoa e podem ser desligadas uma a uma no Registry.

4.3. A Query API filtra por qualquer uma delas em `kind`. A Admin.Web aceita as classes novas em perfil, política e curadoria.

4.4. **Critérios de aceite:** mudança de taxa em uma debênture já emitida fica `Held`; `kind=Debenture` lista só debêntures; `kind=CDB` lista só CDBs.

### 5. Critérios de saída

- Suíte completa verde.
- Compose zerado: os itens de `debts.json` entram e são consultáveis na classe certa.
- `docs/spec/` descreve o que foi implementado.

## Em aberto (não bloqueia)

1. O código SELIC se repete entre vencimentos também em produção, ou só no ambiente de teste? A regra 2.1 serve aos dois casos.
2. Quais são os valores de `type` para LTN, NTN-F, NTN-C e outros títulos? Até haver payload, são recusados.
3. LCI não tem amostra: a regra segue a da LCA e é testada com payload sintético.
4. Periodicidade de juros e tipo de amortização de CRI, CRA e debênture: criar campos ou esperar o fluxo completo? Até lá ficam só no bruto.
5. Dados de certificação têm emissores de teste. Antes do primeiro ambiente com dado real, decidir como separá-los.

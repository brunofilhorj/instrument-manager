# Fluxo e roadmap

## Caminho de um dado, da fonte ao consumidor

1. O Connector busca ou recebe o dado da fonte e publica `raw.received`.
2. O Raw Landing grava o payload bruto com hash e fonte.
3. O Normalizer aplica o mapeamento, resolve a identidade no crosswalk e emite `instrument.candidate`.
4. O Data Quality valida e detecta conflito entre fontes. Casos de risco vão para curadoria.
5. O Master aplica a survivorship por campo, grava a nova versão e emite `instrument.updated` pelo outbox.
6. O enriquecimento segue caminho próprio: o Normalizer resolve as referências e o Enrichment valida, decide (aplica, pede aprovação ou recusa) e grava.
7. A Query API atualiza o read model e a Distribution publica a mudança aos consumidores.

## Exemplo: opção estruturada

O sistema da corretora publica a operação Call Spread PETR4 30/35 como um item `relatedProducts`, com duas pernas sobre PETR4. O item é validado contra a definição `FlexibleOption` e vai para aprovação. Aprovado, aparece em `include=relatedProducts` de PETR4. A oferta ao cliente (preço, quantidade mínima, período) chega como `productOfferings` e aparece enquanto estiver aberta e no período.

## Roadmap sugerido

## Fase 0 — esqueleto

Ações, units, BDRs, FIIs, ETFs e CDB. Conector do Inoa, Landing, Normalizer, Master com decisão por campo e Query API. O escopo da fonte é uma guarda fixa no código: o que está fora das classes da fase é ignorado com motivo e o bruto fica no Landing (ver `07-fonte-inoa.md`, Decisões da Fase 0).

**Status:** entregue (`.kiro/specs/fase-0-inoa`). Seguem em aberto, à espera de samples, os testes de mapper de unit, BDR e FII com fixture real e o segundo CDB (T-36 e T-37). A dupla ENBR3/ENBR3F (T-35) foi coberta com a ENBR3 simulada a partir da amostra real da ENBR3F.

## Fase 1 — confiança e distribuição

Quality e curadoria, retenção de mudanças, Registry e Admin com escopo configurável por fonte (alvos e modo Active, Shadow ou Off, substituindo a guarda fixa da Fase 0), e eventos no Kafka com o tópico de estado para qualquer consumidor montar o cadastro.

**Status:** entregue (`.kiro/specs/fase-1-confianca`): Kafka com Avro e Confluent Schema Registry, tópico de estado e `publish-state`, Registry com aprovação e recálculo por política, escopo por fonte com Shadow (Nelogica no ambiente local e em dev), Quality com curadoria, SLA e frescor, retenção por fonte, Cognito com papéis e audiência, Admin.Web e observabilidade com Grafana. O roteiro do README roda do zero no compose, e os critérios de saída têm teste.

Seguem em aberto:

- Nelogica com payload real e respostas às perguntas do `06-fonte-nelogica.md`. Até lá, o Shadow roda com fixtures sintéticos, que provam o mecanismo, não a qualidade da fonte.
- A política de campo não tem edição na Admin.Web: a proposta vai pela Admin.Api e só a aprovação é pela Web.
- O recálculo por política não fecha a issue que ele mesmo resolveu; o curador descarta.
- Passar um alvo de Off para Active não recalcula sozinho: o histórico de uma fonte de cadastro exige `reproject --source`. O das outras entra pela aprovação, a partir dos próximos lotes.
- `raw.received` e `raw.stored` continuam nas tabelas do PostgreSQL até o Connectors.Host, e a `candidate_inbox` segue como transporte alternativo ao Kafka.
- Autenticação no MSK e provisionamento na AWS (Cognito, Grafana e Prometheus da empresa).
- Teste de contrato comum para fontes e adaptadores de entrada (ver `14-checklist.md`).

As fases 2 e 3 são de enriquecimento: acrescentam ao cadastro o que vem de fora dele, por claims (campo do instrumento) ou por faceta (dado com dono e regra próprios, servido com `include=`).

## Fase 2 — enriquecimento

Dividida em três, com um preparo antes (2.0), para manter a numeração das demais. A regra comum: o sistema conhece o tipo do dado, nunca o produtor.

### Fase 2.0 — base única antes da produção

Contratos Avro e schema do banco voltam a uma versão só, alterada no lugar até o fim da Fase 3, com detecção de banco desatualizado. Vem antes da 2.1.

**Status:** entregue (`.kiro/specs/fase-2.0-base-pre-producao`).

### Fase 2.1 — esteira de enriquecimento

Base para plugar qualquer enriquecimento: fonte sem código fixo, contrato único, tipos e políticas no Registry, aprovação configurável, referência pendente que se resolve, campo cadastral de outra fonte e `include=` com autorização.

**Status:** entregue (`.kiro/specs/fase-2.1-esteira-enriquecimento`). Uma fonte e um tipo fictícios passam pela esteira só com configuração no Registry, com aprovação na Admin.Web. O roteiro do README roda do zero no compose, e os critérios de saída têm teste.

Seguem em aberto:

- Nenhuma fonte real usa a esteira ainda. Os fixtures sintéticos provam o mecanismo, não a qualidade de uma fonte.
- A cascata de identidade não usa `INTERNAL_CODE` nem `BBG_TICKER`: o item que só traz um deles fica pendente. Decidido: entram na cascata, restritos à própria fonte, na T-01 da 2.2.
- `include=` só mostra a visão atual, sem `asOf`.
- Audiência de parceiro e entrada por HTTP.

### Fase 2.2 — pricing

Tipo `pricing` com os campos essenciais, pregão, liquidez, ofertas e renda fixa básica; validação, seleção por política, defasagem, alerta de divergência entre fontes e histórico. Começa por um preparo que vale para qualquer tipo: código da própria fonte na identidade e contexto do instrumento na validação. Fonte real a definir.

**Status:** especificada em `.kiro/specs/fase-2.2-pricing`.

### Fase 2.3 — produtos relacionados

Definição, produto, componente e oferta, para BTC, COE, opções flexíveis, termo e outros. Fonte real a definir. Depende só da 2.1.

**Status:** especificada em `.kiro/specs/fase-2.3-produtos-relacionados`.

### Fase 2.4 — renda fixa: balcão e Tesouro

LF, LCI, LCA, LCD, CRI, CRA, debêntures de balcão, LFT e NTN-B do Inoa, cada produto na sua classe, e a identidade do Tesouro por código SELIC e vencimento. Antecipada da Fase 3, porque sem ela toda renda fixa entra como CDB. Depende só da 2.1.

**Status:** entregue (`.kiro/specs/fase-2.4-renda-fixa`). As amostras de certificação de balcão e Tesouro entram na classe certa pelo roteiro do README, do zero no compose, e os critérios de aceite têm teste. Não há amostra de LCI: a regra é testada com payload sintético.

### Adiado da Fase 2

Sem fase definida: diferença entre preço de mercado e de modelo, fechamento derivado, calendário de pregão, Redis, throttle, retenção amostrada, estatística de BTC da B3 e snapshot que fecha produtos ausentes.

## Fase 3 — enriquecimento externo e renda fixa ampliada

Pricing externo pela esteira (preço de modelo), o que falta da renda fixa depois da 2.4 (linhas da B3, demais títulos públicos, fluxo de juros e amortização), fundos completos, enriquecedores de análise e Streaming Gateway opcional.

**Critério de saída: congelar a base.** A `v1` dos contratos Avro e a `V001` de cada diário deixam de mudar no lugar. Saem os testes que exigem versão única e a seção "Antes da produção" do `AGENTS.md`; passam a valer versão nova, compatibilidade backward e expand/contract. O `SchemaRunner` recusa versão de banco que o código não conhece; com expand/contract, é preciso aceitar o banco à frente do código. Se antes disso surgir um ambiente com dado a preservar ou um consumidor externo, o congelamento é antecipado.

## Fase 4 — Data Lake

O Data Lake do negócio como consumidor: os tópicos `events` e `state` (já entregues na Fase 1) e um snapshot diário em Parquet no S3 gravado pelo Distribution, com layout e colunas combinados com o time do Lake.

## Fase 5 — derivativos e eventos corporativos

Expansão do cadastro: opções e futuros do Inoa (produto, subjacente como referência pendente, ticker com vigência até o vencimento), eventos corporativos com calendário de eventos e vencimentos, e o ajuste da série de preço por evento. Saiu da Fase 2 por ser cadastro, não enriquecimento.

## Fora do roadmap por ora

Faceta de prateleira (`isPublic`, `isPublishable`, `adminApprovalStatus` do Inoa). O desenho continua no `07-fonte-inoa.md` e no ADR "Prateleira como faceta".

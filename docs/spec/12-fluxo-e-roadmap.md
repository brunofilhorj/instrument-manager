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

Enriquecer é acrescentar ao cadastro o que vem de fora dele, por claims (campo do instrumento) ou por faceta (dado com dono e regra próprios, servido com `include=`). É o assunto da Fase 2 e de parte da Fase 3.

## Fase 2 — enriquecimento

Dividida em três, com um preparo antes (2.0), para manter a numeração das demais. A regra comum: o sistema conhece o tipo do dado, nunca o produtor.

### Fase 2.0 — base única antes da produção

Contratos Avro e schema do banco voltam a uma versão só, alterada no lugar até o congelamento da base, com detecção de banco desatualizado. Vem antes da 2.1.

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

LF, LCI, LCA, LCD, CRI, CRA, debêntures de balcão, LFT e NTN-B do Inoa, cada produto na sua classe, e a identidade do Tesouro por código SELIC e vencimento. Antecipada da renda fixa ampliada, porque sem ela toda renda fixa entra como CDB. Depende só da 2.1.

**Status:** entregue (`.kiro/specs/fase-2.4-renda-fixa`). As amostras de certificação de balcão e Tesouro entram na classe certa pelo roteiro do README, do zero no compose, e os critérios de aceite têm teste. Não há amostra de LCI: a regra é testada com payload sintético.

### Adiado da Fase 2

Sem fase definida: diferença entre preço de mercado e de modelo, fechamento derivado, calendário de pregão, Redis, throttle, retenção amostrada, estatística de BTC da B3 e snapshot que fecha produtos ausentes.

## Fase 3 — fundos, renda fixa ampliada e novos enriquecimentos

Dividida em entregas curtas. Cada uma tem a própria spec e pode ser feita, adiada ou trocada de ordem sem travar as outras, salvo a dependência indicada.

| Entrega | Escopo | Depende de | Falta para começar |
| --- | --- | --- | --- |
| 3.1 — fundos | Cadastro completo de fundos do Inoa: taxas, cotização, mínimos, classificação, gestor, administrador e custodiante | — | Nada: há amostra de quatro fundos |
| 3.2 — renda fixa: B3 e demais títulos públicos | Linhas de renda fixa negociadas na B3, LTN, NTN-F e NTN-C | 2.4 | Amostra de LTN, NTN-F e NTN-C. As linhas da B3 já têm |
| 3.3 — renda fixa: juros e amortização | Fluxo de pagamentos de debênture, CRI, CRA e Tesouro | 2.4 | Amostra com o cronograma; as atuais só trazem periodicidade e tipo |
| 3.4 — preço de modelo | Pricing externo pela esteira, com base `Model` | 2.2 | Formato do que o Pricing externo publica |
| 3.5 — análises | `IFacetEnricher` e Enrichers.Host | 2.1; e 2.2, se a análise usar preço | Definir a primeira análise |
| 3.6 — acesso restrito | Perfis de leitura, criados no Admin, que limitam quem vê um tipo de enriquecimento (ver `11-solucao-e-acesso.md`, Acesso restrito) | 2.1 | Definir os primeiros perfis e confirmar os grupos por escritório no AD |

## Fase 4 — derivativos e eventos corporativos

Expansão do cadastro. Não depende da Fase 3 e pode andar em paralelo. A atenção é no código: a 3.1, a 3.2 e a 4.1 alteram o mapeador do Inoa, então, com pouca gente, faça uma por vez.

| Entrega | Escopo | Depende de | Falta para começar |
| --- | --- | --- | --- |
| 4.1 — opções, futuros e termo | Instrumentos do Inoa, com produto, ativo-objeto e ticker com vigência até o vencimento | — | Nada: há amostra das três classes |
| 4.2 — eventos corporativos e calendário | Proventos, desdobramentos e afins, calendário de eventos e vencimentos | — | Fonte e amostra |
| 4.3 — ajuste da série de preço | Ajuste do histórico de preço por evento corporativo | 2.2 e 4.2 | — |

**Ativo-objeto (4.1).** O derivativo é cadastrado mesmo que o ativo-objeto ainda não exista. O vínculo fica em aberto, com o código recebido, e é preenchido quando o ativo chegar. Em futuros, o ativo-objeto pode ser um índice ou indicador que não está no cadastro.

**Termo.** São duas coisas ligadas pelo ativo-objeto. O código negociado (ex.: `POMM3T`) é instrumento e entra na 4.1. A operação estruturada, com prazo e preço a termo, é produto `Forward` da 2.3.

## Congelamento da base

Marco próprio, sem fase: a `v1` dos contratos Avro e a `V001` de cada diário deixam de mudar no lugar. Acontece **antes da Fase 5**, porque o Data Lake é consumidor externo, ou antes disso, no primeiro ambiente com dado a preservar ou no primeiro consumidor externo.

Saem os testes que exigem versão única e a seção "Antes da produção" do `AGENTS.md`; passam a valer versão nova, compatibilidade backward e expand/contract. O `SchemaRunner` recusa versão de banco que o código não conhece; com expand/contract, é preciso aceitar o banco à frente do código.

O que ficar das fases 3 e 4 para depois do congelamento segue as regras novas.

## Fase 5 — Data Lake

Última fase, independente das demais: publica o que já existir, e cada escopo novo entra depois. Um host próprio, o DataLake, lê os tópicos internos, consolida e publica em tópicos `im.datalake.*`, só para o Lake (ver `09-eventos.md`, Tópicos do Data Lake).

| Entrega | Escopo | Depende de |
| --- | --- | --- |
| 5.1 — host e tópicos | Host DataLake, tópicos por escopo, acesso por tópico e carga inicial | Congelamento da base; cada escopo, da fase que o produz (o restrito, da 3.6) |
| 5.2 — snapshot diário | Parquet no S3, com a mesma separação por escopo, para carga inicial e reconciliação | 5.1 |

Combine o layout e as colunas com o time do Lake antes do congelamento, para não descobrir requisito tarde.

## Ordem sugerida

1. 2.2 e 2.3, já especificadas.
2. 3.1 e 4.1, que já têm amostra.
3. 3.2 a 3.6, 4.2 e 4.3, conforme chegarem amostras, fontes e definições.
4. Congelamento da base.
5. Fase 5.

## Fora do roadmap por ora

Faceta de prateleira (`isPublic`, `isPublishable`, `adminApprovalStatus` do Inoa). O desenho continua no `07-fonte-inoa.md` e no ADR "Prateleira como faceta".

Streaming Gateway: espera um consumidor que precise de assinatura no navegador.

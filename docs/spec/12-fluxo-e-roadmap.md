# Fluxo e roadmap

## Caminho de um dado, da fonte ao consumidor

1. O Connector busca ou recebe o dado da fonte e publica `raw.received`.
2. O Raw Landing grava o payload bruto com hash e fonte.
3. O Normalizer aplica o mapeamento, resolve a identidade no crosswalk e emite `instrument.candidate`.
4. O Data Quality valida e detecta conflito entre fontes. Casos de risco vão para curadoria.
5. O Master aplica a survivorship por campo, grava a nova versão e emite `instrument.updated` pelo outbox.
6. Pricing, Enrichers e Related Products Linker reagem ao evento e atualizam suas facetas, cada um no seu ritmo.
7. A Query API atualiza o read model e a Distribution publica a mudança aos consumidores.

## Exemplo: opção estruturada

Uma operação estruturada é aberta no sistema da corretora e publica um `RelatedProductEvent` com as pernas. O Related Products Linker vincula cada perna e o subjacente ao produto. Quem consultar qualquer um desses instrumentos com `include=relatedProducts` recebe `StructuredOperation: [{productId, role, state}]`. Quando a operação fecha, o vínculo muda para encerrado e o evento chega aos assinantes. O BTC da B3 usa o mesmo caminho, a partir dos arquivos públicos diários.

## Roadmap sugerido

## Fase 0 — esqueleto

Ações, units, BDRs, FIIs, ETFs e CDB. Conector do Inoa, Landing, Normalizer, Master com decisão por campo e Query API. O escopo da fonte é uma guarda fixa no código: o que está fora das classes da fase é ignorado com motivo e o bruto fica no Landing (ver `07-fonte-inoa.md`, Decisões da Fase 0).

**Status:** entregue (`.kiro/specs/fase-0-inoa`). Seguem em aberto, à espera de samples, a dupla ENBR3/ENBR3F com dado real, os testes de mapper de unit, BDR e FII com fixture real e o segundo CDB (T-35 a T-37).

## Fase 1 — confiança e distribuição

Quality e curadoria, retenção de mudanças, Registry e Admin com escopo configurável por fonte (alvos e modo Active, Shadow ou Off, substituindo a guarda fixa da Fase 0), e eventos no Kafka com o tópico de estado para qualquer consumidor montar o cadastro.

**Status:** entregue (`.kiro/specs/fase-1-confianca`): Kafka com Avro e Confluent Schema Registry, tópico de estado e `publish-state`, Registry com aprovação e recálculo por política, escopo por fonte com Shadow (Nelogica no ambiente local e em dev), Quality com curadoria, SLA e frescor, retenção por fonte, Cognito com papéis e audiência, Admin.Web e observabilidade com Grafana. O roteiro do README roda do zero no compose, e os critérios de saída têm teste.

Seguem em aberto:

- Nelogica com payload real e respostas às perguntas do `06-fonte-nelogica.md`. Até lá, o Shadow roda com fixtures sintéticos, que provam o mecanismo, não a qualidade da fonte.
- A política de campo não tem edição na Admin.Web: a proposta vai pela Admin.Api e só a aprovação é pela Web.
- O recálculo por política não fecha a issue que ele mesmo resolveu; o curador descarta.
- Passar um alvo de Off para Active não recalcula sozinho: o histórico exige `reproject --source`.
- `raw.received` e `raw.stored` continuam nas tabelas do PostgreSQL até o Connectors.Host, e a `candidate_inbox` segue como transporte alternativo ao Kafka.
- Autenticação no MSK e provisionamento na AWS (Cognito, Grafana e Prometheus da empresa).
- Teste de contrato comum para fontes e adaptadores de entrada (ver `14-checklist.md`).

As fases 2 e 3 são de enriquecimento: acrescentam ao cadastro o que vem de fora dele, por claims (campo do instrumento) ou por faceta (dado com dono e regra próprios, servido com `include=`).

## Fase 2 — enriquecimento: cadastro, market data e produtos relacionados

Plataforma de enriquecimento (registro de faceta, escopo por faceta, referência pendente, `include=` com autorização), enriquecimento cadastral campo a campo por uma segunda fonte, market data com controle de preço (Nelogica em Active, Inoa em Shadow; validação, seleção, divergência, mudança de patamar e fechamento) e produtos relacionados com interface genérica, com o BTC da B3 como primeira fonte real e operações estruturadas pelo contrato.

**Status:** especificada em `.kiro/specs/fase-2-enriquecimento`.

## Fase 3 — enriquecimento externo e renda fixa ampliada

Pricing externo via Kafka (preço de modelo), debêntures, títulos públicos e fundos completos, enriquecedores de análise e Streaming Gateway opcional.

## Fase 4 — Data Lake

O Data Lake do negócio como consumidor: os tópicos `events` e `state` (já entregues na Fase 1) e um snapshot diário em Parquet no S3 gravado pelo Distribution, com layout e colunas combinados com o time do Lake.

## Fase 5 — derivativos e eventos corporativos

Expansão do cadastro: opções e futuros do Inoa (produto, subjacente como referência pendente, ticker com vigência até o vencimento), eventos corporativos com calendário de eventos e vencimentos, e o ajuste da série de preço por evento. Saiu da Fase 2 por ser cadastro, não enriquecimento.

## Fora do roadmap por ora

Faceta de prateleira (`isPublic`, `isPublishable`, `adminApprovalStatus` do Inoa). O desenho continua no `07-fonte-inoa.md` e no ADR "Prateleira como faceta".

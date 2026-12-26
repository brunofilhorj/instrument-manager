# Checklist

## Dados

- [ ] Modelo canônico do núcleo definido por classe de ativo (renda variável, renda fixa, fundos; opções como derivativo de renda variável). *Fase 0: ações, units, BDRs, FIIs, ETFs e CDB.*

- [x] ID interno e crosswalk de identificadores. *Fase 0: UUID v7 e `Instrument_Aliases`.*

- [x] Proveniência guardada por campo. *Fase 0: claim com fonte, `ObservedAt` e `RecordedAt`.*

- [x] Política de survivorship por campo documentada. *`04-survivorship.md` e a semente de `FieldPolicy`.*

## Integração

- [ ] Interface de plugin para fontes com contrato de teste. *Fase 0: `IInstrumentSource` e `IInstrumentMapper` existem; falta o teste de contrato comum.*

- [x] Backfill e replay a partir do Raw Landing. *Fase 0: reprocessamento idempotente e CLI de reprojeção.*

- [x] Contratos de evento com schema registry e compatibilidade backward. *Fase 1: Avro no Confluent Schema Registry, com teste de compatibilidade backward contra as versões guardadas em `Contracts/Schemas`. Fase 2.0: até o congelamento da base, antes da Fase 5, cada evento tem só a `v1`.*

- [ ] Direitos de uso e redistribuição dos dados de cada fornecedor revisados

- [ ] Adaptadores de entrada (broker, REST, arquivo, banco) passam no mesmo teste de contrato

- [ ] Streaming Gateway: autorização por faceta, conflation e retomada pelo último evento recebido

## Qualidade

- [x] Regras de validação e SLA de frescor por fonte. *Fase 1: validação no Domain, Held e Pending na survivorship; SLA de frescor no `SourceProfile` (Inoa, 26 h), com issue `SourceFreshness` e alerta no Grafana.*

- [x] Fila de curadoria com override auditado. *Fase 1: Quality com issue, dono, SLA e trilha (`issue_event`); a decisão volta ao Master como claim da curadoria, com validade opcional.*

- [ ] Reconciliação periódica com os sistemas de origem de produtos

## Operação

- [x] Idempotência em todos os consumidores. *Fase 0: Landing, Normalizer e Master. Fase 1: consumidores Kafka por `EventId` (candidate e `dq.resolved` no Master, `dq.*` no Quality) e Registry.Client pela versão.*

- [x] Dead-letter queue e reprocessamento. *Fase 1: `.dlq` por tópico, comando de reprocessamento e métrica de tamanho e idade.*

- [x] Métricas: atraso por fonte, conflitos, cobertura de campos. *Fase 1: Prometheus e painéis do Grafana em `ops/grafana/`.*

- [x] Tracing ponta a ponta com ID de lote. *Fase 1: OpenTelemetry com o contexto nos cabeçalhos do Kafka e na coluna `trace_parent`; o `CorrelationId` é o lote.*

## Segurança

- [ ] Autenticação entre serviços (mTLS/OAuth2). *Fase 1: APIs com JWT do Cognito e client credentials dos hosts para o Registry. Falta a autenticação no MSK (IAM ou SASL) na AWS.*

- [x] Controle de acesso por faceta (estratégias podem ser sensíveis). *Fase 2.1: cada tipo de enriquecimento lista as audiências que podem lê-lo, e o `include=` omite o tipo para as demais. As audiências de parceiro ainda não existem, só `internal`.*

- [x] Trilha de auditoria de mudanças e overrides. *Fase 1: versões do Registry com autor, revisor e auditoria; trilha da issue; claim da curadoria com quem decidiu.*

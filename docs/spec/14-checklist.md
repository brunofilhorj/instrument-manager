# Checklist

## Dados

- [ ] Modelo canônico do núcleo definido por classe de ativo (renda variável, renda fixa, fundos; opções como derivativo de renda variável). *Fase 0: ações, units, BDRs, FIIs, ETFs e CDB.*

- [x] ID interno e crosswalk de identificadores. *Fase 0: UUID v7 e `Instrument_Aliases`.*

- [x] Proveniência guardada por campo. *Fase 0: claim com fonte, `ObservedAt` e `RecordedAt`.*

- [x] Política de survivorship por campo documentada. *`04-survivorship.md` e a semente de `FieldPolicy`.*

## Integração

- [ ] Interface de plugin para fontes com contrato de teste. *Fase 0: `IInstrumentSource` e `IInstrumentMapper` existem; falta o teste de contrato comum.*

- [x] Backfill e replay a partir do Raw Landing. *Fase 0: reprocessamento idempotente e CLI de reprojeção.*

- [ ] Contratos de evento com schema registry e compatibilidade backward

- [ ] Direitos de uso e redistribuição dos dados de cada fornecedor revisados

- [ ] Adaptadores de entrada (broker, REST, arquivo, banco) passam no mesmo teste de contrato

- [ ] Streaming Gateway: autorização por faceta, conflation e retomada pelo último evento recebido

## Qualidade

- [ ] Regras de validação e SLA de frescor por fonte

- [ ] Fila de curadoria com override auditado

- [ ] Reconciliação periódica com sistemas de estratégia

## Operação

- [ ] Idempotência em todos os consumidores. *Fase 0: Landing, Normalizer e Master.*

- [ ] Dead-letter queue e reprocessamento

- [ ] Métricas: atraso por fonte, conflitos, cobertura de campos

- [ ] Tracing ponta a ponta com ID de lote

## Segurança

- [ ] Autenticação entre serviços (mTLS/OAuth2)

- [ ] Controle de acesso por faceta (estratégias podem ser sensíveis)

- [ ] Trilha de auditoria de mudanças e overrides

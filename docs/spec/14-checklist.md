# Checklist

## Dados

- [ ] Modelo canônico do núcleo definido por classe de ativo (renda variável, renda fixa, fundos; opções como derivativo de renda variável)

- [ ] ID interno e crosswalk de identificadores

- [ ] Proveniência guardada por campo

- [ ] Política de survivorship por campo documentada

## Integração

- [ ] Interface de plugin para fontes com contrato de teste

- [ ] Backfill e replay a partir do Raw Landing

- [ ] Contratos de evento com schema registry e compatibilidade backward

- [ ] Direitos de uso e redistribuição dos dados de cada fornecedor revisados

- [ ] Adaptadores de entrada (broker, REST, arquivo, banco) passam no mesmo teste de contrato

- [ ] Streaming Gateway: autorização por faceta, conflation e retomada pelo último evento recebido

## Qualidade

- [ ] Regras de validação e SLA de frescor por fonte

- [ ] Fila de curadoria com override auditado

- [ ] Reconciliação periódica com sistemas de estratégia

## Operação

- [ ] Idempotência em todos os consumidores

- [ ] Dead-letter queue e reprocessamento

- [ ] Métricas: atraso por fonte, conflitos, cobertura de campos

- [ ] Tracing ponta a ponta com ID de lote

## Segurança

- [ ] Autenticação entre serviços (mTLS/OAuth2)

- [ ] Controle de acesso por faceta (estratégias podem ser sensíveis)

- [ ] Trilha de auditoria de mudanças e overrides

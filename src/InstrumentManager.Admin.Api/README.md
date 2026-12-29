# InstrumentManager.Admin.Api

Módulo da aplicação [`api`](../InstrumentManager.Api/README.md). As chaves `Admin:*` abaixo valem com o módulo sozinho; na aplicação, as comuns vêm de `Shared:*`.

Registry da configuração: perfis de fonte, política de campo, SLA de curadoria e retenção, versionados, com aprovação por quatro olhos e auditoria. O desenho está em [`docs/spec/10-infra-e-configuracao.md`](../../docs/spec/10-infra-e-configuracao.md) (Persistência do Registry) e na decisão 9 de `.kiro/specs/fase-1-confianca/design.md`.

## Quando usar

Para propor, revisar e ativar configuração que os hosts leem. Toda mudança tem autor, motivo e data; quem propõe não aprova. A API exige JWT: leitura com `reader`, `admin` ou `approver`; propor e enviar com `admin`; aprovar ou rejeitar com `approver`. Autor e revisor vêm do token.

## Quando não usar

Não grave claim nem decida survivorship aqui. Os hosts não leem estas tabelas: carregam a versão Active pela API (Registry.Client).

## Componentes

- `AdminSchema`: migrações de `registry_item`, `registry_version` e `registry_audit`, idempotentes.
- `RegistryStore`: propor, enviar para aprovação, aprovar, rejeitar e ativar, cada operação numa transação com a linha de auditoria.
- `RegistryWorkflow`: regras puras das transições, do quatro olhos e da vigência.
- `RegistrySeed`: carga inicial com os padrões do código como versão 1 Active.
- `RegistryEndpoints`: a API do Registry em `/registry` (itens, versões, Active, auditoria, propor, enviar, aprovar, rejeitar). O fluxo completo está em `InstrumentManager.Admin.Api.http`.
- `RegistryActivationEvent`: o `source.registered` ou `policy.changed` de cada versão ativada, gravado na `admin_outbox` na mesma transação.
- `DueVersionActivator` e `ActivationWorker`: ativam as versões aprovadas quando o `effective_from` chega.
- `OutboxDispatcher` e `OutboxWorker`: publicam a `admin_outbox` no `im.admin.v1` (ou no log, com o Kafka desligado).
- `EventLogHandler` e `EventLogStore`: diário de eventos (decisão 25 do [design da Fase 1](../../.kiro/specs/fase-1-confianca/design.md)). Com o Kafka ligado, consomem `im.admin.v1`, `im.dq.v1`, `im.instrument.events.v1` e `im.ingest.v1` (grupo `admin.event-log`) e gravam cada envelope em `admin_event_log`, deduplicado pelo `EventId`.
- `EventEndpoints`: `GET /events` (papel `admin`) junta o diário com a `registry_audit`, da mais recente para a mais antiga. Filtros: `origin` (`registry` ou o tópico), `type` (o tipo, ou um prefixo terminado em ponto, como `dq.`), `q` (texto no subject, na correlation ou no payload), `limit` (até 200) e `before` (o `nextCursor` da página anterior).
- `EventLogRetentionWorker`: apaga do diário, a cada hora, o que passou de `Admin:EventLog:RetentionDays` (30 por padrão). A trilha do Registry não é apagada.

A connection string é `ConnectionStrings:Admin`. O Kafka é configurado em `Admin:Kafka` (`Enabled`, `BootstrapServers`, `SchemaRegistryUrl`).

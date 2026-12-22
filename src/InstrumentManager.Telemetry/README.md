# InstrumentManager.Telemetry

OpenTelemetry dos hosts (decisão 23 do design da Fase 1).

- `AddInstrumentManagerTelemetry(configuration, serviceName)`: traces e métricas de todas as fontes e medidores
  `InstrumentManager.*`, mais o que o .NET emite para ASP.NET Core e HttpClient. Exporta por OTLP quando
  `OTEL_EXPORTER_OTLP_ENDPOINT` está configurado (no compose, `http://otel-collector:4317`).
- `PipelineTracing`: spans das etapas do lote. Onde a passagem entre hosts é uma tabela (`raw_batches`,
  `normalizer_outbox`, `outbox` do Master), a linha guarda o `traceparent` W3C de quem a gravou e a etapa seguinte
  abre o span como filho dele. No Kafka, o contexto vai nos cabeçalhos (`InstrumentManager.Messaging`).
  Todo span do lote leva `im.correlation_id` (o `BatchId`).

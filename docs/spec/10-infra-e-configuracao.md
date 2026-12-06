# Infra e configuração

## O que é o Landing

É a caixa de entrada do sistema. Toda mensagem de uma fonte é gravada, exatamente como chegou, antes de qualquer interpretação, com hash, fonte e horário. Nada é alterado depois. Isso dá três coisas: **auditoria** (o que a fonte realmente enviou), **depuração** (por que um valor ficou assim) e **reprocessamento** (se um mapeamento ou uma política mudar, o sistema reaplica sobre o histórico sem pedir de novo ao fornecedor). Na AWS, é um bucket S3.

Padrão sugerido para a Nelogica, ajustável no Registry: guardar por 12 meses toda mensagem que alterou o hash cadastral, e uma amostra de uma por minuto por instrumento por 30 dias, passando para classes de armazenamento mais baratas com o tempo.

## Infraestrutura na AWS

| Necessidade | Serviço sugerido | Observação |
| --- | --- | --- |
| Barramento de eventos | Amazon MSK (Kafka) | Tópicos `im.*`. Serverless ou provisionado, conforme o volume. |
| Schema Registry | AWS Glue Schema Registry | Integra com MSK; Avro, Protobuf ou JSON Schema. |
| Banco relacional | Aurora PostgreSQL | Master, Quality, CorporateActions, StrategyLinker e Admin. Outbox na mesma transação. |
| Preços | Aurora PostgreSQL com partições por tempo | A extensão TimescaleDB não está disponível no RDS/Aurora. Como o preço pode ter atraso, o particionamento resolve. |
| Cache | Amazon ElastiCache (Redis ou Valkey) | Último preço, hash cadastral e backplane do SignalR. |
| Busca | Amazon OpenSearch Service | Read model da Query API. |
| Landing | Amazon S3 | Prefixos por fonte, data e hora; lifecycle por fonte; criptografia com KMS. |
| Outras entradas | Amazon MQ (RabbitMQ) e SQS | Adaptadores do contrato IInstrumentSource. |
| Computação | ECS Fargate (ou EKS, se já for o padrão) | Um serviço por projeto, workers e APIs em contêineres .NET 10. |
| Entrada HTTP | ALB; API Gateway se houver parceiros | O ALB aceita WebSocket para o Streaming Gateway. |
| Segredos e identidade | Secrets Manager, IAM e Cognito (parceiros) | Credenciais das fontes e OAuth2 dos parceiros, se vierem. |
| Observabilidade | OpenTelemetry com CloudWatch e X-Ray | Ou a stack que a empresa já usa. |
| Alertas da curadoria | SNS, SES ou webhook de chat | Escalonamento de SLA. |

## O que é configurável

| Item | Onde | Como |
| --- | --- | --- |
| Campos críticos e grupos | Registry (SourcePolicy) | Por classe de ativo e por caminho. O padrão vem no código; o Admin ajusta. |
| Ordem de fontes, MaxAge, tolerância e confiança mínima | Registry | Por campo e por fonte. |
| SLA de curadoria | Registry | Por criticidade e classe, com etapas de escalonamento (aviso, responsável, alerta). |
| Retenção e amostragem do Landing | Registry | Por fonte; vira lifecycle no S3 e filtro de amostragem. |
| Tabelas de tradução (instrumentType, exchange, status) | Registry | Versionadas; mudar uma tabela reprocessa o que foi para quarentena. |
| Throttle de preço | Registry | Por tipo de instrumento. |

Regras: configuração versionada, com auditoria e aprovação, e vigência futura opcional. Uma mudança de política emite `policy.changed` e dispara recálculo em lote. Os padrões seguros no código valem se o Registry estiver indisponível.

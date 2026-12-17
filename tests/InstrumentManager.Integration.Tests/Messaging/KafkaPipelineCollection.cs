namespace InstrumentManager.Integration.Tests.Messaging;

/// <summary>
/// Pipeline com PostgreSQL, Kafka e Schema Registry. Os tópicos são os de produção (<c>im.*</c>), compartilhados
/// pelos testes da coleção: cada teste usa um banco isolado e filtra as mensagens pela chave dos seus instrumentos.
/// </summary>
[CollectionDefinition(Name)]
public sealed class KafkaPipelineCollection : ICollectionFixture<PostgresFixture>, ICollectionFixture<KafkaFixture>
{
    public const string Name = "kafka-pipeline";
}

using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Enrichment.Persistence;
using InstrumentManager.Landing.Persistence;
using InstrumentManager.Master.Persistence;
using InstrumentManager.Normalizer.Persistence;
using InstrumentManager.Persistence;
using InstrumentManager.Quality.Persistence;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Antes da produção a tabela muda na própria <c>V001</c> do diário (AGENTS.md, "Antes da produção").
/// Este teste sai no congelamento, no fim da Fase 3.
/// </summary>
public sealed class SingleMigrationTests
{
    [Fact]
    public void Before_production_every_journal_has_only_the_first_migration()
    {
        SchemaRunner[] runners =
        [
            LandingSchema.Runner,
            IdentitySchema.Runner,
            NormalizerSchema.Runner,
            MasterSchema.Runner,
            AdminSchema.Runner,
            QualitySchema.Runner,
            EnrichmentSchema.Runner,
        ];

        Assert.All(runners, runner => Assert.Equal(1, runner.CurrentVersion));
    }
}

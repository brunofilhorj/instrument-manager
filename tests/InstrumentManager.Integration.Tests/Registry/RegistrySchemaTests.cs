using System.Text.Json;
using InstrumentManager.Admin.Api.Persistence;
using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Domain;
using Npgsql;

namespace InstrumentManager.Integration.Tests.Registry;

[Collection(PostgresCollection.Name)]
public sealed class RegistrySchemaTests(PostgresFixture postgres)
{
    private const string CheckViolation = "23514";
    private const string UniqueViolation = "23505";

    [Fact]
    public async Task Seed_creates_version_one_active_for_each_default_and_is_idempotent()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);

        await AdminSchema.ApplyAsync(bed.DataSource);
        await bed.Store.SeedAsync(RegistrySeed.FromDefaults());

        foreach (var item in RegistrySeed.FromDefaults())
        {
            var active = await bed.Store.GetActiveAsync(item.Kind, item.Key);
            Assert.NotNull(active);
            Assert.Equal(1, active.Number);
            Assert.Equal(RegistryActors.Defaults, active.Author);
            Assert.Null(RegistryContentJson.Validate(item.Kind, item.Key, active.Content));

            var audit = Assert.Single(await bed.Store.ListAuditAsync(active.ItemId));
            Assert.Equal(RegistryAuditAction.Seeded, audit.Action);
            Assert.Null(audit.FromStatus);
            Assert.Equal(RegistryVersionStatus.Active, audit.ToStatus);
        }

        Assert.Equal(6L, await CountAsync(bed, "SELECT count(*) FROM registry_version"));
    }

    [Theory]
    [InlineData("Local", "Shadow")]
    [InlineData("Development", "Shadow")]
    [InlineData("Staging", "Off")]
    [InlineData("Production", "Off")]
    public void Seed_uses_the_nelogica_environment_default(string environmentName, string expectedMode)
    {
        var item = Assert.Single(
            RegistrySeed.FromDefaults(environmentName),
            candidate => candidate.Key == KnownSources.Nelogica);
        using var content = JsonDocument.Parse(item.Content);

        Assert.False(content.RootElement.GetProperty("canCreateInstruments").GetBoolean());
        Assert.Equal(
            expectedMode,
            content.RootElement.GetProperty("targets")[0].GetProperty("mode").GetString());
    }

    [Fact]
    public async Task Database_rejects_approver_equal_to_author_ignoring_case_and_spaces()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var violation = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            bed,
            "UPDATE registry_version SET status = 'Approved', approver = ' ALICE ' WHERE version_id = @versionId",
            pending.VersionId));

        Assert.Equal(CheckViolation, violation.SqlState);
        Assert.Equal("ck_registry_version_four_eyes", violation.ConstraintName);
    }

    [Fact]
    public async Task Database_rejects_reviewed_status_without_approver()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var violation = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            bed,
            "UPDATE registry_version SET status = 'Approved' WHERE version_id = @versionId",
            pending.VersionId));

        Assert.Equal("ck_registry_version_reviewed", violation.ConstraintName);
    }

    [Fact]
    public async Task Database_allows_a_single_active_version_per_item()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var violation = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            bed,
            "UPDATE registry_version SET status = 'Active', approver = 'bob' WHERE version_id = @versionId",
            pending.VersionId));

        Assert.Equal(UniqueViolation, violation.SqlState);
        Assert.Equal("ux_registry_version_single_active", violation.ConstraintName);
        Assert.Equal(1, (await bed.ActiveInoaProfileAsync()).Number);
    }

    private static async Task ExecuteAsync(RegistryTestBed bed, string sql, Guid versionId)
    {
        await using var command = bed.DataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("versionId", versionId);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(RegistryTestBed bed, string sql)
    {
        await using var command = bed.DataSource.CreateCommand(sql);
        return (long)(await command.ExecuteScalarAsync())!;
    }
}

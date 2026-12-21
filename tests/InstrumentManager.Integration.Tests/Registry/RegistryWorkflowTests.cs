using InstrumentManager.Admin.Api.Registry;
using InstrumentManager.Domain;
using InstrumentManager.Domain.Registry;

namespace InstrumentManager.Integration.Tests.Registry;

[Collection(PostgresCollection.Name)]
public sealed class RegistryWorkflowTests(PostgresFixture postgres)
{
    [Fact]
    public async Task Approval_by_another_person_activates_and_supersedes_the_previous_version()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var seeded = await bed.ActiveInoaProfileAsync();
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var active = RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob", "Revisado com a curadoria."));

        Assert.Equal(RegistryVersionStatus.Active, active.Status);
        Assert.Equal(2, active.Number);
        Assert.Equal("bob", active.Approver);
        Assert.Equal(active.VersionId, (await bed.ActiveInoaProfileAsync()).VersionId);
        Assert.Equal(RegistryVersionStatus.Superseded, (await bed.Store.GetVersionAsync(seeded.VersionId))!.Status);

        var audit = await bed.Store.ListAuditAsync(active.ItemId);
        Assert.Equal(
            [
                RegistryAuditAction.Seeded,
                RegistryAuditAction.Proposed,
                RegistryAuditAction.Submitted,
                RegistryAuditAction.Approved,
                RegistryAuditAction.Superseded,
                RegistryAuditAction.Activated,
            ],
            audit.Select(entry => entry.Action));
        Assert.Equal([RegistryActors.Defaults, "alice", "alice", "bob", "bob", "bob"], audit.Select(entry => entry.Actor));
    }

    [Theory]
    [InlineData("alice")]
    [InlineData(" Alice ")]
    public async Task Author_cannot_approve_own_change(string approver)
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var result = await bed.Store.ApproveAsync(pending.VersionId, approver);

        Assert.False(result.IsSuccess);
        Assert.Equal("registry.four-eyes", result.Error!.Code);
        Assert.Equal(RegistryVersionStatus.PendingApproval, (await bed.Store.GetVersionAsync(pending.VersionId))!.Status);
        Assert.Equal(1, (await bed.ActiveInoaProfileAsync()).Number);
        Assert.Equal(3, (await bed.Store.ListAuditAsync(pending.ItemId)).Count);
    }

    [Fact]
    public async Task Author_cannot_reject_own_change()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var result = await bed.Store.RejectAsync(pending.VersionId, "alice", "Desisti.");

        Assert.Equal("registry.four-eyes", result.Error?.Code);
    }

    [Fact]
    public async Task Rejected_version_cannot_be_approved_later()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var rejected = RegistryTestBed.Succeeded(await bed.Store.RejectAsync(pending.VersionId, "bob", "FII ainda não tem fonte de comparação."));
        var approval = await bed.Store.ApproveAsync(pending.VersionId, "carol");

        Assert.Equal(RegistryVersionStatus.Rejected, rejected.Status);
        Assert.Equal("FII ainda não tem fonte de comparação.", rejected.ReviewReason);
        Assert.Equal("registry.invalid-transition", approval.Error?.Code);
        Assert.Equal(1, (await bed.ActiveInoaProfileAsync()).Number);
    }

    [Fact]
    public async Task Rejection_requires_a_reason()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));

        var result = await bed.Store.RejectAsync(pending.VersionId, "bob", " ");

        Assert.Equal("registry.missing-field", result.Error?.Code);
    }

    [Fact]
    public async Task Draft_must_be_submitted_before_approval()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var draft = RegistryTestBed.Succeeded(await bed.Store.ProposeAsync(RegistryTestBed.InoaProfileChange("alice")));

        var result = await bed.Store.ApproveAsync(draft.VersionId, "bob");

        Assert.Equal("registry.invalid-transition", result.Error?.Code);
        Assert.Equal(RegistryVersionStatus.Draft, (await bed.Store.GetVersionAsync(draft.VersionId))!.Status);
    }

    [Fact]
    public async Task Approved_version_with_future_effective_date_activates_only_when_due()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var effectiveFrom = RegistryTestBed.Start.AddDays(3);
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice", effectiveFrom));

        var approved = RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob"));
        var early = await bed.Store.ActivateAsync(pending.VersionId);
        bed.Clock.Now = effectiveFrom;
        var active = RegistryTestBed.Succeeded(await bed.Store.ActivateAsync(pending.VersionId));

        Assert.Equal(RegistryVersionStatus.Approved, approved.Status);
        Assert.Equal("registry.not-yet-effective", early.Error?.Code);
        Assert.Equal(RegistryVersionStatus.Active, active.Status);
        Assert.Equal(active.VersionId, (await bed.ActiveInoaProfileAsync()).VersionId);
        Assert.Equal(RegistryActors.Scheduler, (await bed.Store.ListAuditAsync(active.ItemId))[^1].Actor);
    }

    [Fact]
    public async Task Newer_version_taking_effect_cancels_the_older_scheduled_one()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var effectiveFrom = RegistryTestBed.Start.AddDays(3);
        var scheduled = await ApprovedAsync(bed, effectiveFrom);

        var newer = await ApprovedAsync(bed, effectiveFrom: null);
        bed.Clock.Now = effectiveFrom;
        var late = await bed.Store.ActivateAsync(scheduled.VersionId);

        Assert.Equal(RegistryVersionStatus.Active, newer.Status);
        Assert.Equal(RegistryVersionStatus.Superseded, (await bed.Store.GetVersionAsync(scheduled.VersionId))!.Status);
        Assert.Empty(await bed.Store.ListDueAsync());
        Assert.Equal("registry.invalid-transition", late.Error?.Code);
        Assert.Equal(newer.VersionId, (await bed.ActiveInoaProfileAsync()).VersionId);
        var cancelled = Assert.Single(
            await bed.Store.ListAuditAsync(newer.ItemId),
            entry => entry.VersionId == scheduled.VersionId && entry.Action == RegistryAuditAction.Superseded);
        Assert.Equal(RegistryVersionStatus.Approved, cancelled.FromStatus);
        Assert.Contains($"versão {newer.Number}", cancelled.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Scheduled_versions_in_sequence_both_take_effect()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var first = await ApprovedAsync(bed, RegistryTestBed.Start.AddDays(3));
        var second = await ApprovedAsync(bed, RegistryTestBed.Start.AddDays(5));

        bed.Clock.Now = RegistryTestBed.Start.AddDays(3);
        RegistryTestBed.Succeeded(await bed.Store.ActivateAsync(first.VersionId));
        Assert.Equal(RegistryVersionStatus.Approved, (await bed.Store.GetVersionAsync(second.VersionId))!.Status);

        bed.Clock.Now = RegistryTestBed.Start.AddDays(5);
        RegistryTestBed.Succeeded(await bed.Store.ActivateAsync(second.VersionId));
        Assert.Equal(second.VersionId, (await bed.ActiveInoaProfileAsync()).VersionId);
    }

    [Fact]
    public async Task Scheduled_version_newer_than_the_one_taking_effect_is_kept()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var older = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));
        var scheduled = await ApprovedAsync(bed, RegistryTestBed.Start.AddDays(3));

        RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(older.VersionId, "bob"));

        Assert.Equal(RegistryVersionStatus.Approved, (await bed.Store.GetVersionAsync(scheduled.VersionId))!.Status);
    }

    /// <summary>O job de vigência e a aprovação da mais nova ao mesmo tempo: nenhum trava o outro e a mais nova vale.</summary>
    [Fact]
    public async Task Activation_job_racing_a_newer_approval_leaves_the_newer_version_active()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        for (var round = 1; round <= 10; round++)
        {
            var due = bed.Clock.Now.AddHours(1);
            var scheduled = await ApprovedAsync(bed, due);
            var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice"));
            bed.Clock.Now = due;

            var approval = bed.Store.ApproveAsync(pending.VersionId, "bob");
            await Task.WhenAll(approval, bed.Store.ActivateAsync(scheduled.VersionId));

            RegistryTestBed.Succeeded(await approval);
            Assert.Equal(pending.VersionId, (await bed.ActiveInoaProfileAsync()).VersionId);
        }
    }

    private static async Task<RegistryVersion> ApprovedAsync(RegistryTestBed bed, DateTimeOffset? effectiveFrom)
    {
        var pending = await bed.PendingAsync(RegistryTestBed.InoaProfileChange("alice", effectiveFrom));
        return RegistryTestBed.Succeeded(await bed.Store.ApproveAsync(pending.VersionId, "bob"));
    }

    [Fact]
    public async Task Proposal_with_content_the_domain_rejects_is_not_stored()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var invalid = RegistryTestBed.InoaProfileChange("alice") with { Content = """{"sourceId":"inoa","targets":null}""" };

        var result = await bed.Store.ProposeAsync(invalid);

        Assert.Equal("registry.invalid-content", result.Error?.Code);
        Assert.Single(await bed.Store.ListAuditAsync((await bed.ActiveInoaProfileAsync()).ItemId));
    }

    [Fact]
    public async Task Source_profile_key_must_match_its_source()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var otherKey = RegistryTestBed.InoaProfileChange("alice") with { Key = KnownSources.Curatorship };

        var result = await bed.Store.ProposeAsync(otherKey);

        Assert.Equal("registry.invalid-content", result.Error?.Code);
    }

    [Fact]
    public async Task Proposal_for_a_new_item_starts_at_version_one()
    {
        await using var bed = await RegistryTestBed.CreateAsync(postgres);
        var proposal = RegistryTestBed.NewSourceProfile("new-source", "alice");

        var draft = RegistryTestBed.Succeeded(await bed.Store.ProposeAsync(proposal));

        Assert.Equal(1, draft.Number);
        Assert.Equal(RegistryVersionStatus.Draft, draft.Status);
        Assert.Null(await bed.Store.GetActiveAsync(RegistryItemKind.SourceProfile, proposal.Key));
    }
}

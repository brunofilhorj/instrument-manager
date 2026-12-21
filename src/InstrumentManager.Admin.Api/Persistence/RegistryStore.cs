using InstrumentManager.Admin.Api.Registry;
using Npgsql;

namespace InstrumentManager.Admin.Api.Persistence;

/// <summary>
/// Persistência versionada do Registry. Cada operação roda numa transação que trava a versão, aplica a
/// regra de <see cref="RegistryWorkflow"/>, grava a mudança e a linha de auditoria juntas. Toda ativação grava
/// também, na mesma transação, o evento da <see cref="RegistryActivationEvent"/> na <c>admin_outbox</c>. Falha esperada
/// (transição inválida, quatro olhos, vigência futura) volta como <see cref="RegistryResult"/> e não grava nada.
/// </summary>
public sealed class RegistryStore(NpgsqlDataSource dataSource, TimeProvider clock)
{
    private static readonly Func<RegistryVersion, DateTimeOffset, RegistryError?> NoExtraRule = (_, _) => null;

    private static readonly Func<RegistryVersion, DateTimeOffset, RegistryError?> NotBeforeEffective = (version, now) =>
        RegistryWorkflow.IsEffective(version.EffectiveFrom, now) ? null : RegistryError.NotYetEffective(version.EffectiveFrom!.Value);

    /// <summary>
    /// Cria a versão 1 Active de cada item que ainda não existe, com o evento dela, para o tópico compactado começar
    /// com a configuração inicial. Item existente fica como está.
    /// </summary>
    public async Task SeedAsync(IReadOnlyList<RegistrySeedItem> items, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var now = clock.GetUtcNow();

        foreach (var item in items)
            await SeedItemAsync(connection, transaction, item, now, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Grava uma nova versão em Draft, com o número seguinte do item (criando o item se preciso).</summary>
    public Task<RegistryResult> ProposeAsync(RegistryProposal proposal, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var invalid = CheckProposal(proposal);
        return invalid is not null
            ? Task.FromResult(RegistryResult.Failure(invalid))
            : InTransactionAsync((connection, transaction) => InsertDraftAsync(connection, transaction, proposal, cancellationToken), cancellationToken);
    }

    /// <summary>Envia o rascunho para aprovação.</summary>
    public Task<RegistryResult> SubmitAsync(Guid versionId, string actor, CancellationToken cancellationToken = default) =>
        MoveAsync(versionId, RegistryVersionStatus.PendingApproval, actor, NoExtraRule, async step =>
        {
            await RegistryVersionSql.MarkSubmittedAsync(step.Connection, step.Transaction, versionId, cancellationToken);
            var submitted = step.Version with { Status = RegistryVersionStatus.PendingApproval };
            await AuditAsync(step, submitted, RegistryAuditAction.Submitted, actor, reason: null, cancellationToken);
            return submitted;
        }, cancellationToken);

    /// <summary>
    /// Aprova a versão pendente. Quem propôs não aprova. Sem vigência futura, a versão vira Active na
    /// mesma transação e a anterior vira Superseded; com vigência futura, fica Approved até a ativação.
    /// </summary>
    public Task<RegistryResult> ApproveAsync(Guid versionId, string approver, string? reason = null, CancellationToken cancellationToken = default) =>
        MoveAsync(versionId, RegistryVersionStatus.Approved, approver, FourEyes(approver), async step =>
        {
            var approved = await ReviewAsync(step, RegistryVersionStatus.Approved, approver, reason, cancellationToken);
            return RegistryWorkflow.IsEffective(approved.EffectiveFrom, step.Now)
                ? await ActivateLockedAsync(step with { Version = approved }, approver, cancellationToken)
                : approved;
        }, cancellationToken);

    /// <summary>Rejeita a versão pendente, com motivo. O quatro olhos vale também para rejeitar.</summary>
    public Task<RegistryResult> RejectAsync(Guid versionId, string reviewer, string reason, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(reason)
            ? Task.FromResult(RegistryResult.Failure(RegistryError.MissingField(nameof(reason))))
            : MoveAsync(versionId, RegistryVersionStatus.Rejected, reviewer, FourEyes(reviewer), step =>
                ReviewAsync(step, RegistryVersionStatus.Rejected, reviewer, reason, cancellationToken), cancellationToken);

    /// <summary>Ativa uma versão aprovada cuja vigência já chegou, substituindo a Active do item.</summary>
    public Task<RegistryResult> ActivateAsync(Guid versionId, CancellationToken cancellationToken = default) =>
        MoveAsync(versionId, RegistryVersionStatus.Active, RegistryActors.Scheduler, NotBeforeEffective, step =>
            ActivateLockedAsync(step, RegistryActors.Scheduler, cancellationToken), cancellationToken);

    public async Task<RegistryVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await RegistryVersionSql.FindAsync(connection, versionId, cancellationToken);
    }

    public async Task<RegistryVersion?> GetActiveAsync(RegistryItemKind kind, string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await RegistryVersionSql.FindActiveAsync(connection, kind, key, cancellationToken);
    }

    public async Task<IReadOnlyList<RegistryAuditEntry>> ListAuditAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await RegistryAuditSql.ListAsync(connection, itemId, cancellationToken);
    }

    public async Task<IReadOnlyList<RegistryItem>> ListItemsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await RegistryItemSql.ListAsync(connection, cancellationToken);
    }

    public async Task<RegistryItem?> FindItemAsync(RegistryItemKind kind, string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await RegistryItemSql.FindAsync(connection, kind, key, cancellationToken);
    }

    public async Task<IReadOnlyList<RegistryVersion>> ListVersionsAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await RegistryVersionSql.ListByItemAsync(connection, itemId, cancellationToken);
    }

    /// <summary>Versões aprovadas com vigência futura que já chegou: as que o job de ativação deve ativar.</summary>
    public async Task<IReadOnlyList<Guid>> ListDueAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await RegistryVersionSql.ListDueIdsAsync(connection, clock.GetUtcNow(), cancellationToken);
    }

    private static Func<RegistryVersion, DateTimeOffset, RegistryError?> FourEyes(string reviewer) =>
        (version, _) => RegistryWorkflow.CheckFourEyes(version.Author, reviewer);

    private static RegistryError? CheckProposal(RegistryProposal proposal)
    {
        if (string.IsNullOrWhiteSpace(proposal.Key))
            return RegistryError.MissingField(nameof(proposal.Key));
        if (string.IsNullOrWhiteSpace(proposal.Author))
            return RegistryError.MissingField(nameof(proposal.Author));
        if (string.IsNullOrWhiteSpace(proposal.Reason))
            return RegistryError.MissingField(nameof(proposal.Reason));

        return RegistryContentJson.Validate(proposal.Kind, proposal.Key, proposal.Content);
    }

    private async Task<RegistryResult> InsertDraftAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RegistryProposal proposal,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var itemId = await RegistryItemSql.LockOrCreateAsync(connection, transaction, proposal.Kind, proposal.Key, now, cancellationToken);
        var number = await RegistryVersionSql.NextNumberAsync(connection, transaction, itemId, cancellationToken);
        var draft = new RegistryVersion(
            Guid.CreateVersion7(), itemId, proposal.Kind, proposal.Key, number, RegistryVersionStatus.Draft,
            proposal.Content, proposal.Author, proposal.Reason, Approver: null, ReviewReason: null, proposal.EffectiveFrom, now);

        await RegistryVersionSql.InsertAsync(connection, transaction, draft, activatedAt: null, cancellationToken);
        await AuditCreatedAsync(connection, transaction, draft, RegistryAuditAction.Proposed, cancellationToken);
        return RegistryResult.Success(draft);
    }

    private static async Task SeedItemAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RegistrySeedItem item,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var itemId = await RegistryItemSql.InsertIfMissingAsync(connection, transaction, item.Kind, item.Key, now, cancellationToken);
        if (itemId is null)
            return;

        var active = new RegistryVersion(
            Guid.CreateVersion7(), itemId.Value, item.Kind, item.Key, Number: 1, RegistryVersionStatus.Active,
            item.Content, RegistryActors.Defaults, RegistrySeed.Reason, Approver: null, ReviewReason: null, EffectiveFrom: null, now);

        await RegistryVersionSql.InsertAsync(connection, transaction, active, activatedAt: now, cancellationToken);
        await AuditCreatedAsync(connection, transaction, active, RegistryAuditAction.Seeded, cancellationToken);
        await OutboxSql.InsertAsync(connection, transaction, RegistryActivationEvent.For(active, now), cancellationToken);
    }

    /// <summary>
    /// Esqueleto comum das transições: trava o item e a versão, confere a transição e a regra extra, aplica.
    /// O item vem primeiro porque ativar mexe em outras versões dele: na ordem inversa, o job de vigência e uma
    /// aprovação simultânea esperariam um pelo outro.
    /// Ator em branco é falha antes de abrir a transação.
    /// </summary>
    private Task<RegistryResult> MoveAsync(
        Guid versionId,
        RegistryVersionStatus target,
        string actor,
        Func<RegistryVersion, DateTimeOffset, RegistryError?> rule,
        Func<TransitionStep, Task<RegistryVersion>> apply,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(actor))
            return Task.FromResult(RegistryResult.Failure(RegistryError.MissingField(nameof(actor))));

        return InTransactionAsync(async (connection, transaction) =>
        {
            await RegistryItemSql.LockByVersionAsync(connection, transaction, versionId, cancellationToken);
            var version = await RegistryVersionSql.LockAsync(connection, transaction, versionId, cancellationToken);
            if (version is null)
                return RegistryResult.Failure(RegistryError.VersionNotFound(versionId));

            var now = clock.GetUtcNow();
            var error = RegistryWorkflow.CheckTransition(version.Status, target) ?? rule(version, now);
            if (error is not null)
                return RegistryResult.Failure(error);

            return RegistryResult.Success(await apply(new TransitionStep(connection, transaction, version, now)));
        }, cancellationToken);
    }

    private static async Task<RegistryVersion> ReviewAsync(
        TransitionStep step,
        RegistryVersionStatus outcome,
        string reviewer,
        string? reason,
        CancellationToken cancellationToken)
    {
        var reviewed = step.Version with { Status = outcome, Approver = reviewer, ReviewReason = reason };
        await RegistryVersionSql.MarkReviewedAsync(step.Connection, step.Transaction, reviewed, step.Now, cancellationToken);
        var action = outcome == RegistryVersionStatus.Approved ? RegistryAuditAction.Approved : RegistryAuditAction.Rejected;
        await AuditAsync(step, reviewed, action, reviewer, reason, cancellationToken);
        return reviewed;
    }

    // O item já vem travado do MoveAsync, para que duas ativações do mesmo item não corram juntas.
    // O evento entra na mesma transação: versão Active sem evento (ou o contrário) não acontece.
    private static async Task<RegistryVersion> ActivateLockedAsync(TransitionStep step, string actor, CancellationToken cancellationToken)
    {
        var (connection, transaction, approved, now) = step;
        var supersededId = await RegistryVersionSql.SupersedeActiveAsync(connection, transaction, approved.ItemId, now, cancellationToken);
        if (supersededId is Guid previous)
            await AuditSupersededAsync(
                step, previous, RegistryVersionStatus.Active, actor, $"Substituída pela versão {approved.Number}.", cancellationToken);

        // A agendada foi escrita sem conhecer esta versão e, ao entrar em vigor, a desfaria.
        var scheduled = await RegistryVersionSql.SupersedeScheduledBeforeAsync(
            connection, transaction, approved.ItemId, approved.Number, now, cancellationToken);
        foreach (var cancelled in scheduled)
            await AuditSupersededAsync(
                step, cancelled, RegistryVersionStatus.Approved, actor,
                $"Cancelada antes da vigência: a versão {approved.Number}, mais nova, entrou em vigor.", cancellationToken);

        await RegistryVersionSql.MarkActiveAsync(connection, transaction, approved.VersionId, now, cancellationToken);
        var active = approved with { Status = RegistryVersionStatus.Active };
        await AuditAsync(step, active, RegistryAuditAction.Activated, actor, reason: null, cancellationToken);
        await OutboxSql.InsertAsync(connection, transaction, RegistryActivationEvent.For(active, now), cancellationToken);
        return active;
    }

    private static Task AuditSupersededAsync(
        TransitionStep step,
        Guid previousId,
        RegistryVersionStatus from,
        string actor,
        string reason,
        CancellationToken cancellationToken) =>
        RegistryAuditSql.InsertAsync(
            step.Connection,
            step.Transaction,
            step.Version.ItemId,
            new RegistryAuditEntry(
                previousId, RegistryAuditAction.Superseded, actor, from, RegistryVersionStatus.Superseded, reason, step.Now),
            cancellationToken);

    /// <summary>Audita a mudança de <c>step.Version</c> (o estado anterior) para <paramref name="changed"/>.</summary>
    private static Task AuditAsync(
        TransitionStep step,
        RegistryVersion changed,
        RegistryAuditAction action,
        string actor,
        string? reason,
        CancellationToken cancellationToken) =>
        RegistryAuditSql.InsertAsync(
            step.Connection,
            step.Transaction,
            changed.ItemId,
            new RegistryAuditEntry(changed.VersionId, action, actor, step.Version.Status, changed.Status, reason, step.Now),
            cancellationToken);

    /// <summary>Audita a criação da versão, que não tem estado anterior; o ator e o motivo são os da própria versão.</summary>
    private static Task AuditCreatedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        RegistryVersion created,
        RegistryAuditAction action,
        CancellationToken cancellationToken) =>
        RegistryAuditSql.InsertAsync(
            connection,
            transaction,
            created.ItemId,
            new RegistryAuditEntry(
                created.VersionId, action, created.Author, FromStatus: null, created.Status, created.Reason, created.CreatedAt),
            cancellationToken);

    /// <summary>Confirma só quando a operação deu certo; falha esperada desfaz tudo.</summary>
    private async Task<RegistryResult> InTransactionAsync(
        Func<NpgsqlConnection, NpgsqlTransaction, Task<RegistryResult>> work,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var result = await work(connection, transaction);
        if (result.IsSuccess)
            await transaction.CommitAsync(cancellationToken);

        return result;
    }

    /// <summary>O que uma transição precisa: a conexão, a transação, a versão travada e o instante da operação.</summary>
    private sealed record TransitionStep(
        NpgsqlConnection Connection,
        NpgsqlTransaction Transaction,
        RegistryVersion Version,
        DateTimeOffset Now);
}

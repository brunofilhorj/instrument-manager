using InstrumentManager.Domain.Registry;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Itens do Registry fixos para montar o Master à mão nos testes, sem Admin.Api.
/// </summary>
public static class RegistryConfigs
{
    /// <summary>A semente de política, padrão do código do <see cref="FieldPolicySet"/>.</summary>
    public static IRegistryConfig<FieldPolicySet> SeedFieldPolicy { get; } =
        new CodeDefaultRegistryConfig<FieldPolicySet>(RegistryItems.FieldPolicySet);

    /// <summary>Retenção com o prazo da <c>candidate_inbox</c> informado e o resto guardado.</summary>
    public static IRegistryConfig<RetentionPolicy> CandidateInboxRetention(int days) =>
        new CodeDefaultRegistryConfig<RetentionPolicy>(
            RegistryItems.RetentionPolicy with { CodeDefault = new RetentionPolicy(sources: [], days, outboxDays: 0) });
}

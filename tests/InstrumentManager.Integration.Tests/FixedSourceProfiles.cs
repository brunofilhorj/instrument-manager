using InstrumentManager.Domain.Registry;
using InstrumentManager.Normalizer.Identity;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Integration.Tests;

/// <summary>
/// Perfis de fonte montados pelo teste. Fonte não informada fica com o padrão do código do ambiente Local.
/// </summary>
internal sealed class FixedSourceProfiles : IRegistryCollection<SourceProfile>
{
    private readonly Dictionary<string, IRegistryConfig<SourceProfile>> _profiles = new(StringComparer.OrdinalIgnoreCase);

    public FixedSourceProfiles(params IRegistryConfig<SourceProfile>[] profiles)
    {
        foreach (var item in RegistryItems.SourceProfiles("Local").CodeDefaults)
            _profiles[item.Key.Key] = new CodeDefaultRegistryConfig<SourceProfile>(item);
        foreach (var profile in profiles)
            _profiles[profile.Current.SourceId] = profile;
    }

    public FixedSourceProfiles(params SourceProfile[] profiles)
        : this(profiles.Select(profile => new CodeDefaultRegistryConfig<SourceProfile>(RegistryItems.SourceProfile(profile))).ToArray())
    {
    }

    public IReadOnlyList<IRegistryConfig<SourceProfile>> All => _profiles.Values.ToArray();

    public IRegistryConfig<SourceProfile>? Find(string key) => _profiles.GetValueOrDefault(key);
}

internal static class IdentityResolverExtensions
{
    /// <summary>Resolve como a fonte de cadastro.</summary>
    public static Task<IdentityDecision> ResolveAsync(this IdentityResolver resolver, IdentityRequest request) =>
        resolver.ResolveAsync(request, RegistryDefaults.InoaProfile);
}

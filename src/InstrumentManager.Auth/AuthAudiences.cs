namespace InstrumentManager.Auth;

/// <summary>
/// Audiência de negócio da chamada (<c>internal</c> ou <c>partner:&lt;id&gt;</c>), distinta do <c>aud</c> do JWT.
/// As APIs internas só aceitam <see cref="Internal"/>.
/// </summary>
public static class AuthAudiences
{
    public const string ClaimType = "audience";

    public const string Internal = "internal";

    public const string PartnerPrefix = "partner:";

    public static bool IsInternal(string? audience) =>
        string.Equals(audience, Internal, StringComparison.Ordinal);

    public static bool IsPartner(string? audience) =>
        audience is not null
        && audience.StartsWith(PartnerPrefix, StringComparison.Ordinal)
        && audience.Length > PartnerPrefix.Length;
}

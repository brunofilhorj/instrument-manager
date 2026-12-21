namespace InstrumentManager.Auth;

/// <summary>Usuários fixos do emissor local (decisão 21). Cada um tem um papel e audiência interna, salvo o parceiro.</summary>
public static class LocalUsers
{
    public const string Reader = "reader";

    public const string Curator = "curator";

    public const string Approver = "approver";

    public const string Admin = "admin";

    /// <summary>Token de parceiro, para exercitar a recusa das APIs internas.</summary>
    public const string Partner = "partner";

    public const string PartnerAudience = "partner:demo";

    public static bool TryGet(string? user, out LocalUser identity)
    {
        identity = user?.Trim().ToLowerInvariant() switch
        {
            Reader => new LocalUser(Reader, [AuthRoles.Reader], AuthAudiences.Internal),
            Curator => new LocalUser(Curator, [AuthRoles.Curator], AuthAudiences.Internal),
            Approver => new LocalUser(Approver, [AuthRoles.Approver], AuthAudiences.Internal),
            Admin => new LocalUser(Admin, [AuthRoles.Admin], AuthAudiences.Internal),
            Partner => new LocalUser(Partner, [AuthRoles.Reader], PartnerAudience),
            _ => default,
        };
        return identity.Name is not null;
    }
}

/// <summary>Identidade emitida no token local.</summary>
public readonly record struct LocalUser(string Name, IReadOnlyList<string> Roles, string Audience);

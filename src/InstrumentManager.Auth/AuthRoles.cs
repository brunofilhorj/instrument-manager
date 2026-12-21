namespace InstrumentManager.Auth;

/// <summary>Papéis das APIs (requisito 8.2). No Cognito, cada um é um grupo do user pool.</summary>
public static class AuthRoles
{
    public const string Reader = "reader";

    public const string Curator = "curator";

    public const string Approver = "approver";

    public const string Admin = "admin";

    public static readonly IReadOnlyList<string> All = [Reader, Curator, Approver, Admin];
}

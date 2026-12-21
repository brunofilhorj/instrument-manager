namespace InstrumentManager.Auth;

/// <summary>Pedido de token no emissor local: usuário fixo ou client credentials do Registry.</summary>
public sealed record LocalTokenRequest(string? User, string? ClientId, string? ClientSecret, string? GrantType);

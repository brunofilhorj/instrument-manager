namespace InstrumentManager.Auth;

/// <summary>
/// Emissor JWT. Em dev, stag e prod aponta para o Cognito; no <c>Local</c> o emissor local assina com a chave simétrica.
/// A validação do token é a mesma: issuer, audience, assinatura e validade.
/// </summary>
public sealed class AuthenticationOptions
{
    public const string SectionName = "Authentication";

    /// <summary>Issuer do JWT (URL do user pool no Cognito, ou o issuer local).</summary>
    public string Authority { get; set; } = string.Empty;

    /// <summary>Audience do JWT (<c>aud</c> ou, no access token do Cognito, <c>client_id</c>).</summary>
    public string Audience { get; set; } = "instrument-manager";

    public bool RequireHttpsMetadata { get; set; } = true;

    public LocalAuthenticationOptions Local { get; set; } = new();
}

/// <summary>Chave e usuários do emissor local. Só vale no ambiente <c>Local</c>.</summary>
public sealed class LocalAuthenticationOptions
{
    public string Issuer { get; set; } = "https://instrument-manager.local";

    /// <summary>Segredo HMAC-SHA256, só para testes e compose. Não use fora do ambiente Local.</summary>
    public string SigningKey { get; set; } = string.Empty;

    public int TokenLifetimeMinutes { get; set; } = 60;

    public string RegistryClientId { get; set; } = "im-registry";

    public string RegistryClientSecret { get; set; } = "local-registry-secret";
}

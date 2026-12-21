using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace InstrumentManager.Auth;

/// <summary>
/// Emite JWT HMAC no ambiente Local. Os testes e o compose usam o mesmo formato que o Cognito:
/// papéis, audiência de negócio e validade.
/// </summary>
public sealed class LocalTokenIssuer
{
    private readonly AuthenticationOptions _options;
    private readonly TimeProvider _clock;
    private readonly SigningCredentials _credentials;

    public LocalTokenIssuer(AuthenticationOptions options, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        _options = options;
        _clock = clock;
        _credentials = new SigningCredentials(SecurityKey(options.Local.SigningKey), SecurityAlgorithms.HmacSha256);
    }

    public LocalToken Issue(LocalUser user)
    {
        var now = _clock.GetUtcNow();
        var lifetime = TimeSpan.FromMinutes(Math.Max(1, _options.Local.TokenLifetimeMinutes));
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Name),
            new(ClaimTypes.NameIdentifier, user.Name),
            new(AuthAudiences.ClaimType, user.Audience),
        };
        foreach (var role in user.Roles)
            claims.Add(new Claim("role", role));

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: now.Add(lifetime).UtcDateTime,
            signingCredentials: _credentials);

        return new LocalToken(new JwtSecurityTokenHandler().WriteToken(token), (int)lifetime.TotalSeconds);
    }

    public string Issuer =>
        string.IsNullOrWhiteSpace(_options.Authority) ? _options.Local.Issuer : _options.Authority;

    public static SymmetricSecurityKey SecurityKey(string signingKey)
    {
        if (string.IsNullOrWhiteSpace(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
            throw new InvalidOperationException("Authentication:Local:SigningKey must be at least 32 bytes.");

        return new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey));
    }
}

/// <summary>Resposta no formato OAuth2 de token de acesso.</summary>
public sealed record LocalToken(string AccessToken, int ExpiresIn);

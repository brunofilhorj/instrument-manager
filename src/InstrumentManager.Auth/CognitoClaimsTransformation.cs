using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;

namespace InstrumentManager.Auth;

/// <summary>
/// Normaliza o token do Cognito: grupos viram papéis e o access token sem <c>aud</c> continua válido
/// quando o <c>client_id</c> confere. A claim de audiência de negócio precisa vir no token.
/// </summary>
public sealed class CognitoClaimsTransformation : IClaimsTransformation
{
    public Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
    {
        if (principal.Identity is not ClaimsIdentity identity || !identity.IsAuthenticated)
            return Task.FromResult(principal);

        foreach (var group in identity.FindAll("cognito:groups").ToArray())
        {
            if (!identity.HasClaim("role", group.Value))
                identity.AddClaim(new Claim("role", group.Value));
        }

        return Task.FromResult(principal);
    }
}

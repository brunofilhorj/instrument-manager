using System.Security.Claims;

namespace InstrumentManager.Auth;

/// <summary>Nome estável de quem chama, gravado como autor, revisor ou ator da curadoria.</summary>
public static class CallerIdentity
{
    public static string Name(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var name = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? user.FindFirstValue("sub")
            ?? user.Identity?.Name;
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Authenticated caller has no subject.");

        return name;
    }

    public static IReadOnlyList<string> Roles(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.FindAll("role")
            .Concat(user.FindAll(ClaimTypes.Role))
            .Select(claim => claim.Value)
            .Where(role => !string.IsNullOrWhiteSpace(role))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}

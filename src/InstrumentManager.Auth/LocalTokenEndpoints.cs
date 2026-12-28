using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace InstrumentManager.Auth;

/// <summary>
/// Emissor local: <c>POST /local/token</c>. Só é mapeado no ambiente <c>Local</c>.
/// Aceita JSON com <c>user</c> ou client credentials (JSON ou formulário).
/// </summary>
public static class LocalTokenEndpoints
{
    public const string OperationName = "IssueLocalToken";

    public static IEndpointRouteBuilder MapLocalTokenEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/local/token", IssueAsync)
            .AllowAnonymous()
            .WithName(OperationName)
            .WithDescription("Devolve o access_token de um usuário fixo. O papel decide o acesso: a fila do Quality pede curator, por exemplo.")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);
        return endpoints;
    }

    private static async Task<IResult> IssueAsync(
        HttpContext context,
        LocalTokenIssuer issuer,
        IOptions<AuthenticationOptions> options)
    {
        var request = await ReadRequestAsync(context);
        if (request is null)
            return Results.ValidationProblem(new Dictionary<string, string[]> { ["user"] = ["Informe user ou client credentials."] });

        if (!string.IsNullOrWhiteSpace(request.User))
        {
            if (!LocalUsers.TryGet(request.User, out var user))
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["user"] = [$"Use um destes usuários: {LocalUsers.Reader}, {LocalUsers.Curator}, {LocalUsers.Approver}, {LocalUsers.Admin}, {LocalUsers.Partner}."],
                });

            return Token(issuer.Issue(user));
        }

        var local = options.Value.Local;
        if (string.Equals(request.ClientId, local.RegistryClientId, StringComparison.Ordinal)
            && string.Equals(request.ClientSecret, local.RegistryClientSecret, StringComparison.Ordinal))
            return Token(issuer.Issue(new LocalUser(local.RegistryClientId, [AuthRoles.Reader], AuthAudiences.Internal)));

        return Results.Unauthorized();
    }

    private static IResult Token(LocalToken token) =>
        Results.Json(new { access_token = token.AccessToken, token_type = "Bearer", expires_in = token.ExpiresIn });

    private static async Task<LocalTokenRequest?> ReadRequestAsync(HttpContext context)
    {
        if (context.Request.HasFormContentType)
        {
            var form = await context.Request.ReadFormAsync();
            return new LocalTokenRequest(form["user"], form["client_id"], form["client_secret"], form["grant_type"]);
        }

        if (!context.Request.HasJsonContentType())
            return null;

        try
        {
            return await context.Request.ReadFromJsonAsync<LocalTokenRequest>();
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}

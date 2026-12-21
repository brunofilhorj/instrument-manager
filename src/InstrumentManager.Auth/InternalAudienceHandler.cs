using Microsoft.AspNetCore.Authorization;

namespace InstrumentManager.Auth;

/// <summary>Lê a claim <c>audience</c> e recusa <c>partner:&lt;id&gt;</c> e qualquer valor que não seja interno.</summary>
public sealed class InternalAudienceHandler : AuthorizationHandler<InternalAudienceRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, InternalAudienceRequirement requirement)
    {
        var audience = context.User.FindFirst(AuthAudiences.ClaimType)?.Value;
        if (AuthAudiences.IsInternal(audience))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}

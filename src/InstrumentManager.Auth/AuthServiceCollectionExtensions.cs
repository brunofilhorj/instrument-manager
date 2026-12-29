using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace InstrumentManager.Auth;

/// <summary>
/// JWT Bearer, audiência interna e papéis. No ambiente <c>Local</c> valida o emissor local;
/// nos demais, o Cognito. A política padrão exige autenticação e audiência <c>internal</c>.
/// </summary>
public static class AuthServiceCollectionExtensions
{
    public const string LocalEnvironment = "Local";

    public static IServiceCollection AddInstrumentManagerAuth(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        // Vários módulos no mesmo processo pedem a autenticação, e o esquema Bearer só pode ser registrado uma vez.
        if (services.Any(service => service.ServiceType == typeof(AuthenticationOptions)))
            return services;

        var options = Bind(configuration, environment);
        services.AddSingleton(options);
        services.AddSingleton<IOptions<AuthenticationOptions>>(new OptionsWrapper<AuthenticationOptions>(options));
        services.TryAddSingleton(TimeProvider.System);
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(jwt => ConfigureJwt(jwt, options, environment));
        services.AddTransient<IClaimsTransformation, CognitoClaimsTransformation>();
        services.AddSingleton<IAuthorizationHandler, InternalAudienceHandler>();
        services.AddAuthorization(auth => ConfigurePolicies(auth));
        if (environment.IsEnvironment(LocalEnvironment))
            services.AddSingleton(new LocalTokenIssuer(options, TimeProvider.System));

        return services;
    }

    public static bool IsLocal(this IHostEnvironment environment) =>
        environment.IsEnvironment(LocalEnvironment);

    private static AuthenticationOptions Bind(IConfiguration configuration, IHostEnvironment environment)
    {
        var options = new AuthenticationOptions();
        configuration.GetSection(AuthenticationOptions.SectionName).Bind(options);
        if (environment.IsEnvironment(LocalEnvironment))
        {
            if (string.IsNullOrWhiteSpace(options.Local.SigningKey))
                throw new InvalidOperationException("Authentication:Local:SigningKey is missing.");
            if (string.IsNullOrWhiteSpace(options.Authority))
                options.Authority = options.Local.Issuer;
            options.RequireHttpsMetadata = false;
            return options;
        }

        if (string.IsNullOrWhiteSpace(options.Authority))
            throw new InvalidOperationException("Authentication:Authority is missing. Point it at the Cognito user pool.");

        return options;
    }

    private static void ConfigureJwt(JwtBearerOptions jwt, AuthenticationOptions options, IHostEnvironment environment)
    {
        jwt.MapInboundClaims = false;
        jwt.RequireHttpsMetadata = options.RequireHttpsMetadata;
        jwt.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = options.Authority,
            ValidateAudience = true,
            ValidAudience = options.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RoleClaimType = "role",
            NameClaimType = "sub",
            AudienceValidator = (audiences, token, _) => AudienceMatches(audiences, token, options.Audience),
        };

        if (environment.IsEnvironment(LocalEnvironment))
        {
            jwt.TokenValidationParameters.IssuerSigningKey = LocalTokenIssuer.SecurityKey(options.Local.SigningKey);
            return;
        }

        jwt.Authority = options.Authority;
    }

    // Access token do Cognito traz client_id no lugar de aud. O JwtBearer entrega JsonWebToken;
    // JwtSecurityToken só aparece quando o host troca o validador.
    private static bool AudienceMatches(IEnumerable<string>? audiences, SecurityToken token, string expected)
    {
        var claims = token switch
        {
            JsonWebToken jwt => jwt.Claims,
            JwtSecurityToken jwt => jwt.Claims,
            _ => [],
        };
        // O id token do Cognito traz o app client em aud, mas identifica o usuário na tela, não autoriza a API.
        if (claims.Any(claim => claim.Type == "token_use" && claim.Value == "id"))
            return false;

        // Com aud presente, só ele vale: client_id diz quem pediu o token, não para qual API.
        var declared = audiences?.ToArray() ?? [];
        if (declared.Length > 0)
            return declared.Contains(expected, StringComparer.Ordinal);

        return claims.Any(claim =>
            claim.Type == "client_id"
            && string.Equals(claim.Value, expected, StringComparison.Ordinal));
    }

    private static void ConfigurePolicies(AuthorizationOptions auth)
    {
        var authenticatedInternal = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new InternalAudienceRequirement())
            .Build();

        auth.FallbackPolicy = authenticatedInternal;
        auth.DefaultPolicy = authenticatedInternal;
        auth.AddPolicy(AuthPolicies.Internal, authenticatedInternal);
        auth.AddPolicy(AuthPolicies.Read, policy => InternalRole(policy, [.. AuthRoles.All]));
        auth.AddPolicy(AuthPolicies.Curate, policy => InternalRole(policy, AuthRoles.Curator));
        auth.AddPolicy(AuthPolicies.ProposeRegistry, policy => InternalRole(policy, AuthRoles.Admin));
        auth.AddPolicy(AuthPolicies.ApproveRegistry, policy => InternalRole(policy, AuthRoles.Approver));
        auth.AddPolicy(AuthPolicies.ReadEvents, policy => InternalRole(policy, AuthRoles.Admin));
        auth.AddPolicy(AuthPolicies.ReadRegistry, policy => InternalRole(policy, AuthRoles.Reader, AuthRoles.Admin, AuthRoles.Approver));
        auth.AddPolicy(AuthPolicies.ReadShadow, policy => InternalRole(policy, AuthRoles.Curator, AuthRoles.Admin, AuthRoles.Approver));
    }

    private static void InternalRole(AuthorizationPolicyBuilder policy, params string[] roles)
    {
        policy.RequireAuthenticatedUser();
        policy.AddRequirements(new InternalAudienceRequirement());
        policy.RequireRole(roles);
    }
}

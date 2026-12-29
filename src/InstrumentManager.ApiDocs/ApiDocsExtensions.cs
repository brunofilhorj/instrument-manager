using InstrumentManager.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Scalar.AspNetCore;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace InstrumentManager.ApiDocs;

/// <summary>
/// Documento OpenAPI e as interfaces sobre ele (Scalar e Swagger UI), iguais em todos os hosts com API.
/// <c>ApiDocs:Interface</c> escolhe quais entram; sem valor, as duas.
/// Só são publicados em <c>Local</c> e <c>Development</c>, sem credencial.
/// </summary>
public static class ApiDocsExtensions
{
    public const string InterfaceKey = "ApiDocs:Interface";

    public const string ScalarPath = "/scalar";

    public const string SwaggerPath = "/swagger";

    private const string DocumentPath = "/openapi/v1.json";

    public static IServiceCollection AddInstrumentManagerApiDocs(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        // Chamado por módulo: repetir aplicaria cada transformação mais de uma vez no mesmo documento.
        if (services.Any(service => service.ServiceType == typeof(ApiDocsMarker)))
            return services;

        services.AddSingleton<ApiDocsMarker>();
        return services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer<BearerSecurityTransformer>();
            options.AddOperationTransformer<BearerSecurityTransformer>();
            options.AddOperationTransformer<LocalTokenRequestTransformer>();
        });
    }

    public static WebApplication MapInstrumentManagerApiDocs(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Environment.IsDevelopment() && !app.Environment.IsLocal())
            return app;

        app.MapOpenApi().AllowAnonymous();
        var selected = SelectedInterface(app.Configuration);
        if (selected is ApiDocsInterface.Scalar or ApiDocsInterface.Both)
            app.MapScalarApiReference(ScalarPath, ConfigureScalar).AllowAnonymous();
        if (selected is ApiDocsInterface.Swagger or ApiDocsInterface.Both)
            app.MapSwaggerUI(SwaggerPath.TrimStart('/'), options => ConfigureSwagger(options, app.Environment.ApplicationName)).AllowAnonymous();
        return app;
    }

    private static ApiDocsInterface SelectedInterface(IConfiguration configuration)
    {
        var value = configuration[InterfaceKey];
        if (string.IsNullOrWhiteSpace(value))
            return ApiDocsInterface.Both;

        // TryParse aceita qualquer número; só os nomes da lista valem.
        var name = Enum.GetNames<ApiDocsInterface>()
            .FirstOrDefault(name => string.Equals(name, value.Trim(), StringComparison.OrdinalIgnoreCase));
        return name is null
            ? throw new InvalidOperationException(
                $"{InterfaceKey} is '{value}'. Use one of: {string.Join(", ", Enum.GetNames<ApiDocsInterface>())}.")
            : Enum.Parse<ApiDocsInterface>(name);
    }

    private static void ConfigureSwagger(SwaggerUIOptions options, string title)
    {
        options.DocumentTitle = title;
        options.SwaggerEndpoint(DocumentPath, title);
        // O validador é um serviço público que receberia o endereço do documento.
        options.ConfigObject.ValidatorUrl = null;
    }

    // Por padrão o Scalar mostra anúncio em localhost e oferece serviços hospedados por ele.
    // Aqui nada sai da máquina: chamadas e tokens vão direto ao host. O proxy precisa ser vazio,
    // porque ausente o script pode cair no proxy público.
    private static void ConfigureScalar(ScalarOptions options) =>
        options
            .HideDeveloperTools()
            .DisableTelemetry()
            .DisableAgent()
            .DisableMcp()
            .DisableDefaultFonts()
            .HideClientButton()
            .WithProxy(string.Empty)
            .AddPreferredSecuritySchemes([BearerSecurityTransformer.SchemeName]);

    private sealed class ApiDocsMarker;
}

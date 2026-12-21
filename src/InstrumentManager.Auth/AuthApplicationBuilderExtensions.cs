using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace InstrumentManager.Auth;

/// <summary>Liga autenticação e autorização, e o emissor local quando o ambiente é <c>Local</c>.</summary>
public static class AuthApplicationBuilderExtensions
{
    public static WebApplication UseInstrumentManagerAuth(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseAuthentication();
        app.UseAuthorization();
        return app;
    }

    public static WebApplication MapInstrumentManagerAuth(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Environment.IsLocal())
            app.MapLocalTokenEndpoints();
        return app;
    }
}

using System.Net;
using System.Net.Http.Json;
using InstrumentManager.Registry.Client;

namespace InstrumentManager.Integration.Tests.RegistryClient;

/// <summary>
/// Admin.Api de mentira: fora do ar (recusa a conexão) ou respondendo com a versão Active configurada.
/// </summary>
internal sealed class StubRegistryApi : HttpMessageHandler
{
    private RegistryActiveVersion? _active;

    public bool IsAvailable { get; private set; }

    public int Calls { get; private set; }

    public static StubRegistryApi Down() => new();

    public static StubRegistryApi Serving(RegistryActiveVersion active) => new() { IsAvailable = true, _active = active };

    public void Serve(RegistryActiveVersion active)
    {
        IsAvailable = true;
        _active = active;
    }

    public RegistryApiClient CreateClient() =>
        new(new HttpClient(this, disposeHandler: false) { BaseAddress = new Uri("http://admin-api.test/") });

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        if (!IsAvailable)
            throw new HttpRequestException("Connection refused (stub).");

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(_active, options: RegistryContent.Options),
        });
    }
}

using InstrumentManager.Auth;
using InstrumentManager.Query.Api;
using InstrumentManager.Query.Api.Instruments;
using InstrumentManager.Telemetry;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddQueryApi(builder.Configuration, builder.Environment);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "query-api");

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi().AllowAnonymous();

app.UseHttpsRedirection();
app.UseInstrumentManagerAuth();
app.MapInstrumentManagerAuth();
app.MapInstrumentEndpoints();

app.Run();

/// <summary>
/// Exposto para os testes de integração com <c>WebApplicationFactory</c>.
/// </summary>
public partial class Program;

using InstrumentManager.Query.Api;
using InstrumentManager.Query.Api.Instruments;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddQueryApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.UseHttpsRedirection();
app.MapInstrumentEndpoints();

app.Run();

/// <summary>
/// Exposto para os testes de integração com <c>WebApplicationFactory</c>.
/// </summary>
public partial class Program;

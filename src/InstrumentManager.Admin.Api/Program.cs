using InstrumentManager.Admin.Api;
using InstrumentManager.Admin.Api.Endpoints;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddAdminApi(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.UseHttpsRedirection();
app.MapRegistryEndpoints();

app.Run();

/// <summary>
/// Interno de propósito: o .NET gera um <c>Program</c> público por host web, e o projeto de testes de
/// integração já enxerga o da Query API. Declarar aqui evita o tipo duplicado.
/// </summary>
internal partial class Program;

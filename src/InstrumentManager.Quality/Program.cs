using InstrumentManager.Quality;
using InstrumentManager.Quality.Endpoints;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddQuality(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.UseHttpsRedirection();
app.MapIssueEndpoints();
app.MapShadowReportEndpoints();
app.MapNotificationEndpoints();

app.Run();

/// <summary>
/// Interno de propósito: o projeto de testes já enxerga o <c>Program</c> público da Query API.
/// </summary>
internal partial class Program;

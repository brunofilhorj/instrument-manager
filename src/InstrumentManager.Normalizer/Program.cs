using InstrumentManager.Normalizer;
using InstrumentManager.Telemetry;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddNormalizer(builder.Configuration, builder.Environment.EnvironmentName);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "normalizer");

var host = builder.Build();
host.Run();

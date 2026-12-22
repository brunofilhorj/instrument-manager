using InstrumentManager.Landing;
using InstrumentManager.Telemetry;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddLanding(builder.Configuration);
builder.Services.AddInstrumentManagerTelemetry(builder.Configuration, "landing");

var host = builder.Build();
host.Run();

using InstrumentManager.Landing;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddLanding(builder.Configuration);

var host = builder.Build();
host.Run();

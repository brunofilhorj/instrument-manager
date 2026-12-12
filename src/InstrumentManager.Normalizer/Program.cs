using InstrumentManager.Normalizer;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddNormalizer(builder.Configuration);

var host = builder.Build();
host.Run();

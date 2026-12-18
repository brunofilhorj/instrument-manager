using InstrumentManager.Normalizer;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddNormalizer(builder.Configuration, builder.Environment.EnvironmentName);

var host = builder.Build();
host.Run();

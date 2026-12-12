using InstrumentManager.Master;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddMaster(builder.Configuration);

var host = builder.Build();
host.Run();

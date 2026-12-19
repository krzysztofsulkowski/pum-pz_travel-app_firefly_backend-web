using Firefly.Admin;

var builder = WebApplication.CreateBuilder(args);
AdminApplication.ConfigureServices(builder);
var app = builder.Build();
AdminApplication.ConfigurePipeline(app);
app.Run();

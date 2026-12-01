using Ruoyu.Study.Student.Service;

// Test-only participant. The benchmark owns the temporary database and its loopback provider.
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:0");
builder.Logging.ClearProviders();
builder.Services.AddLearningGateway(builder.Configuration.GetConnectionString("Benchmark"));
await using var app = builder.Build();
app.MapLearningGateway();
await app.StartAsync();
Console.WriteLine(app.Urls.Single());
await Console.In.ReadLineAsync();
await app.StopAsync();

using Grimoire.Server.Configuration;
using Grimoire.Server.Http;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddTargetConfiguration(builder.Configuration);
builder.Services.AddTargetProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapTargetBoundaryFallbacks();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;

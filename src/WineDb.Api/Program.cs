using Microsoft.EntityFrameworkCore;
using Serilog;
using WineDb.Api;
using WineDb.Core;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((context, config) => config
    .ReadFrom.Configuration(context.Configuration)
    .Enrich.WithProperty("Application", "WineDb.Api")
    .WriteTo.Console(outputTemplate: "{Timestamp:HH:mm:ss} {Level:u3} {Message:lj}{NewLine}{Exception}")
    .WriteTo.Seq(context.Configuration["Seq:Url"] ?? "http://localhost:5341"));

var connectionString = builder.Configuration.GetConnectionString("WineDb") ?? DbDefaults.LocalConnectionString;
builder.Services.AddDbContext<WineDbContext>(o => o.UseSqlServer(connectionString));

builder.Services.AddCors(o => o.AddPolicy("vite", p => p
    .WithOrigins("http://localhost:5173")
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseSerilogRequestLogging();

if (app.Environment.IsDevelopment())
{
    // Only needed while Vite serves the UI on its own port; the built SPA is same-origin.
    app.UseCors("vite");
}

// Serves web/dist, which Vite is configured to build into wwwroot. Absent before the first
// `npm run build`, which is fine — the API still works on its own.
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapWineEndpoints();
app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapFallbackToFile("index.html");

app.Run();

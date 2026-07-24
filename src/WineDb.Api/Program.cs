using Microsoft.Data.SqlClient;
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

// The UI aborts in-flight requests on every keystroke and filter change, which surfaces here as a
// cancelled EF query. That is the client behaving correctly, not a server fault, so it must not be
// a 500 with a stack trace — 499 is nginx's convention for "client went away".
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    // SqlClient reports a cancelled command as a SqlException ("Operation cancelled by user"),
    // not an OperationCanceledException, so both have to be caught — and only when the client
    // really did go away, so a genuine failure still surfaces as a 500.
    catch (Exception ex) when (context.RequestAborted.IsCancellationRequested
                               && ex is OperationCanceledException or SqlException)
    {
        context.Response.StatusCode = 499;
    }
});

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

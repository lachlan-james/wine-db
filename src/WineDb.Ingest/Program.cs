using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Events;
using WineDb.Core;
using WineDb.Ingest;
using WineDb.Ingest.Commands;

var opts = CliOptions.Parse(args);
if (opts is null)
{
    CliOptions.PrintUsage();
    return 2;
}

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddUserSecrets(typeof(Program).Assembly, optional: true)
    .AddEnvironmentVariables("WINEDB_")
    .Build();

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Is(Enum.TryParse<LogEventLevel>(config["Logging:MinimumLevel"], out var level)
        ? level
        : LogEventLevel.Information)
    .Enrich.WithProperty("Application", "WineDb.Ingest")
    .Enrich.WithProperty("Command", opts.Command)
    .WriteTo.Console(outputTemplate: "{Timestamp:HH:mm:ss} {Level:u3} {Message:lj}{NewLine}{Exception}")
    .WriteTo.Seq(config["Seq:Url"] ?? "http://localhost:5341")
    .CreateLogger();

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // Let the command unwind and log rather than dying mid-write.
    Log.Warning("Cancellation requested — finishing the current item.");
    cts.Cancel();
};

var connectionString = config.GetConnectionString("WineDb") ?? DbDefaults.LocalConnectionString;

var dbOptions = new DbContextOptionsBuilder<WineDbContext>()
    .UseSqlServer(connectionString, sql => sql.CommandTimeout(120))
    .Options;

try
{
    await using var db = new WineDbContext(dbOptions);

    // Local-only, single-user tool: applying migrations on start beats a separate manual step.
    var pending = (await db.Database.GetPendingMigrationsAsync(cts.Token)).ToList();
    if (pending.Count > 0)
    {
        Log.Information("Applying {Count} pending migration(s): {Migrations}", pending.Count, pending);
        await db.Database.MigrateAsync(cts.Token);
    }

    var ytDlp = new YtDlpRunner(config["YtDlp:Path"] ?? "yt-dlp");
    var channelId = config["Channel:Id"]
                    ?? throw new InvalidOperationException("Channel:Id is not configured.");
    var delayMs = int.TryParse(config["YtDlp:DelayMs"], out var d) ? d : 2000;

    return opts.Command switch
    {
        "migrate" => 0, // The migration step above is the whole command.
        "sync-videos" => await SyncVideosCommand.RunAsync(db, ytDlp, channelId, opts, cts.Token),
        "fetch-details" => await FetchDetailsCommand.RunAsync(db, ytDlp, delayMs, opts, cts.Token),
        _ => Unknown(opts.Command)
    };
}
catch (OperationCanceledException)
{
    Log.Warning("Cancelled.");
    return 130;
}
catch (Exception ex)
{
    Log.Fatal(ex, "{Command} failed", opts.Command);
    return 1;
}
finally
{
    await Log.CloseAndFlushAsync();
}

static int Unknown(string command)
{
    Log.Error("Unknown command '{Command}'", command);
    CliOptions.PrintUsage();
    return 2;
}

using Anthropic;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Events;
using WineDb.Core;
using WineDb.Ingest;
using WineDb.Ingest.Commands;
using WineDb.Ingest.Extraction;
using WineDb.Ingest.Retail;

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
        "relabel-wines" => await RelabelWinesCommand.RunAsync(db, opts, cts.Token),
        "normalize-grapes" => await NormalizeGrapesCommand.RunAsync(db, opts, cts.Token),
        "normalize-text" => await NormalizeTextCommand.RunAsync(db, opts, cts.Token),
        "sync-retail" => await SyncRetailCommand.RunAsync(db, BuildCatalogue(config), opts, cts.Token),
        "extract-wines" => await ExtractWinesCommand.RunAsync(
            db, BuildExtractor(config), BuildPricing(config), opts, cts.Token),
        "extract-notes" => await ExtractNotesCommand.RunAsync(
            db, BuildNotesExtractor(config), BuildPricing(config), opts, cts.Token),
        "score-verdicts" => await ScoreVerdictsCommand.RunAsync(
            db, BuildScorer(config), BuildScoringPricing(config), opts, cts.Token),
        // Lazy, so the free half of a refresh still runs on a machine with no API key configured.
        "refresh" => await RefreshCommand.RunAsync(
            db, ytDlp, channelId, delayMs,
            new Lazy<WineExtractor>(() => BuildExtractor(config)),
            new Lazy<NotesExtractor>(() => BuildNotesExtractor(config)),
            new Lazy<VerdictScorer>(() => BuildScorer(config)),
            BuildPricing(config),
            BuildScoringPricing(config),
            new Lazy<ShopifyCatalogue>(() => BuildCatalogue(config)),
            opts, cts.Token),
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

static ShopifyCatalogue BuildCatalogue(IConfiguration config)
{
    var http = new HttpClient { Timeout = TimeSpan.FromSeconds(45) };

    // Plain "Mozilla/5.0". The endpoint is public and robots-allowed, but the shop's WAF 403s any
    // User-Agent it doesn't recognise — including a polite one naming this tool, which was tried
    // first. This is the same URL their own storefront calls.
    http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");

    return new ShopifyCatalogue(http, config["Retail:ShopUrl"] ?? "https://www.differentdrop.com");
}

static WineExtractor BuildExtractor(IConfiguration config) =>
    new(BuildClient(config), BuildSettings(config));

static NotesExtractor BuildNotesExtractor(IConfiguration config) =>
    new(BuildClient(config), BuildSettings(config));

static VerdictScorer BuildScorer(IConfiguration config) =>
    new(BuildClient(config), ScoringSettings.FromConfiguration(
        config["Scoring:Model"],
        int.TryParse(config["Scoring:MaxTokens"], out var maxTokens) ? maxTokens : null));

static AnthropicClient BuildClient(IConfiguration config)
{
    // user-secrets first (that's where the key lives), then ANTHROPIC_API_KEY, which the SDK also
    // reads on its own.
    var apiKey = config["Anthropic:ApiKey"]
                 ?? Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")
                 ?? throw new InvalidOperationException(
                     "No Anthropic API key. Set it with: dotnet user-secrets set \"Anthropic:ApiKey\" "
                     + "\"sk-ant-...\" --project src/WineDb.Ingest");

    return new AnthropicClient { ApiKey = apiKey };
}

static ExtractionSettings BuildSettings(IConfiguration config) =>
    ExtractionSettings.FromConfiguration(
        config["Anthropic:Model"],
        config["Anthropic:Effort"],
        int.TryParse(config["Anthropic:MaxTokens"], out var maxTokens) ? maxTokens : null);

static ScoringPricing BuildScoringPricing(IConfiguration config) =>
    new(
        double.TryParse(config["Scoring:InputPerMillionUsd"], out var input) ? input : 1.00,
        double.TryParse(config["Scoring:OutputPerMillionUsd"], out var output) ? output : 5.00,
        double.TryParse(config["Scoring:BatchDiscount"], out var discount) ? discount : 0.50,
        int.TryParse(config["Scoring:EstimatedOutputTokensPerVerdict"], out var est) ? est : 30);

static PricingSettings BuildPricing(IConfiguration config) =>
    new(
        double.TryParse(config["Pricing:InputPerMillionUsd"], out var input) ? input : 5.00,
        double.TryParse(config["Pricing:OutputPerMillionUsd"], out var output) ? output : 25.00,
        double.TryParse(config["Pricing:BatchDiscount"], out var discount) ? discount : 0.50,
        int.TryParse(config["Pricing:EstimatedOutputTokensPerVideo"], out var est) ? est : 700,
        int.TryParse(config["Pricing:EstimatedOutputTokensPerNote"], out var note) ? note : 250);

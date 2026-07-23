using System.ComponentModel;
using System.Diagnostics;
using Serilog;

namespace WineDb.Ingest;

public sealed record YtDlpResult(int ExitCode, IReadOnlyList<string> StdOutLines, string StdErr)
{
    public bool Success => ExitCode == 0;

    /// <summary>yt-dlp writes a lot of routine noise to stderr (stale-version nag, impersonation
    /// warning). Only the last line or two is useful when something actually fails.</summary>
    public string ErrorSummary()
    {
        var lines = StdErr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var errors = lines.Where(l => l.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase)).ToArray();
        var chosen = errors.Length > 0 ? errors : lines.TakeLast(2).ToArray();
        var text = string.Join(" | ", chosen);
        return text.Length > 1000 ? text[..1000] : text;
    }
}

public sealed class YtDlpRunner(string executablePath)
{
    /// <summary>--ignore-config keeps a user-level yt-dlp config from changing our output shape.</summary>
    private static readonly string[] BaseArgs = ["--ignore-config"];

    public async Task<YtDlpResult> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(executablePath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        foreach (var arg in BaseArgs.Concat(args))
        {
            psi.ArgumentList.Add(arg);
        }

        Log.Debug("yt-dlp {Args}", string.Join(' ', psi.ArgumentList));

        using var process = new Process { StartInfo = psi };

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not run yt-dlp at '{executablePath}'. Install it, or set YtDlp:Path in appsettings.json.", ex);
        }

        // Read both streams before waiting: yt-dlp can fill a pipe buffer and deadlock otherwise.
        var stdOutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stdErrTask = process.StandardError.ReadToEndAsync(ct);

        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        var stdOut = await stdOutTask;
        var stdErr = await stdErrTask;

        return new YtDlpResult(
            process.ExitCode,
            stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            stdErr);
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best effort — we're already cancelling.
        }
    }
}

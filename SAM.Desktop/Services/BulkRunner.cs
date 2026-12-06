using System.Diagnostics;
using System.IO;
using System.Text.Json;
using SAM.Core.Models;
using SAM.Core.Steam;
using SAM.Desktop.ViewModels;

namespace SAM.Desktop.Services;

public enum BulkItemState
{
    Success,
    Failed,
    Skipped,
}

public sealed record BulkGameResult(
    uint AppId,
    string Name,
    BulkItemState State,
    int Changed,
    int SkippedProtected,
    string Message);

public sealed class BulkRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly GameLibraryService _library;
    private readonly AchievementCache? _cache;

    public BulkRunner(GameLibraryService library, AchievementCache? cache = null)
    {
        _library = library;
        _cache = cache;
    }

    public async Task<BulkGameResult> RunGameAsync(
        GameSummary game,
        BulkAction action,
        string? apiKey,
        ulong steamId,
        bool dryRun,
        CancellationToken cancellationToken,
        IReadOnlyList<AchievementDefinition>? definitions = null)
    {
        string workerPath = FindWorkerPath();
        if (definitions is null && action is not BulkAction.ResetStats)
        {
            definitions = await _library
                .GetDefinitionsAsync(apiKey, game.AppId, cancellationToken)
                .ConfigureAwait(false);
            if (definitions.Count == 0)
            {
                return new BulkGameResult(
                    game.AppId,
                    game.Name,
                    BulkItemState.Skipped,
                    0,
                    0,
                    "No achievement definitions found.");
            }
        }

        definitions ??= Array.Empty<AchievementDefinition>();

        string? definitionsPath = null;
        try
        {
            var arguments = new List<string>
            {
                "--appid", game.AppId.ToString(),
                "--steamid", steamId.ToString(),
                "--action", action switch
                {
                    BulkAction.LockAll => "lock",
                    BulkAction.ResetStats => "reset",
                    BulkAction.UnlockMissing => "unlock-missing",
                    _ => "unlock",
                },
            };

            if (definitions.Count > 0)
            {
                definitionsPath = Path.Combine(
                    Path.GetTempPath(),
                    $"sam-defs-{game.AppId}-{Guid.NewGuid():N}.json");
                string json = JsonSerializer.Serialize(
                    definitions.Select(d => new { d.Id, d.Permission }).ToList());
                await File.WriteAllTextAsync(definitionsPath, json, cancellationToken)
                    .ConfigureAwait(false);
                arguments.Add("--defs");
                arguments.Add(definitionsPath);
            }

            if (dryRun)
            {
                arguments.Add("--dry-run");
            }

            var startInfo = new ProcessStartInfo(workerPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(workerPath)!,
            };
            foreach (string argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return Failed(game, "Could not start the worker process.");
            }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
            try
            {
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // ignored
                }

                throw;
            }

            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            string? line = stdout
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .LastOrDefault();
            if (string.IsNullOrWhiteSpace(line))
            {
                return Failed(
                    game,
                    string.IsNullOrWhiteSpace(stderr)
                        ? "Worker returned no result."
                        : stderr.Trim());
            }

            WorkerResult? result = JsonSerializer.Deserialize<WorkerResult>(line, JsonOptions);
            if (result is null)
            {
                return Failed(game, "Could not parse worker result.");
            }

            if (!result.Success)
            {
                return Failed(game, result.Error ?? "Unknown worker error.");
            }

            _cache?.Invalidate(game.AppId);
            if (action == BulkAction.UnlockAll)
            {
                game.AchievementTotal = definitions?.Count ?? game.AchievementTotal;
                game.AchievementUnlocked = Math.Max(0, game.AchievementTotal - result.SkippedProtected);
                game.ProgressKnown = true;
            }
            else if (action == BulkAction.LockAll)
            {
                game.AchievementUnlocked = 0;
            }
            else if (action == BulkAction.ResetStats)
            {
                game.AchievementUnlocked = 0;
            }
            else if (action == BulkAction.UnlockMissing && game.ProgressKnown)
            {
                game.AchievementUnlocked = Math.Min(
                    game.AchievementTotal,
                    game.AchievementUnlocked + result.Changed);
            }

            game.NotifyProgressChanged();

            string message = action == BulkAction.ResetStats
                ? "Stats reset."
                : $"{result.Changed}/{result.Total} changed" +
                  (result.SkippedProtected > 0
                      ? $", {result.SkippedProtected} protected skipped"
                      : "");
            if (result.DryRun)
            {
                message = $"Dry run: {result.Total} definitions, nothing changed.";
            }

            return new BulkGameResult(
                game.AppId,
                game.Name,
                BulkItemState.Success,
                result.Changed,
                result.SkippedProtected,
                message);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Failed(game, ex.Message);
        }
        finally
        {
            if (definitionsPath is not null)
            {
                try
                {
                    File.Delete(definitionsPath);
                }
                catch
                {
                    // ignored
                }
            }
        }
    }

    private static BulkGameResult Failed(GameSummary game, string message)
    {
        return new BulkGameResult(game.AppId, game.Name, BulkItemState.Failed, 0, 0, message);
    }

    private static string FindWorkerPath()
    {
        string[] candidates =
        {
            Path.Combine(AppContext.BaseDirectory, "worker", "SAM.Worker.exe"),
            Path.Combine(AppContext.BaseDirectory, "SAM.Worker.exe"),
            Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..", "..", "..", "..", "..",
                "SAM.Worker", "bin", "Debug", "net8.0-windows", "win-x86", "SAM.Worker.exe")),
        };

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "SAM.Worker.exe was not found. Publish the worker next to the app (see build.ps1).");
    }

    private sealed record WorkerResult
    {
        public uint AppId { get; init; }
        public string Action { get; init; } = "";
        public bool Success { get; init; }
        public int Total { get; init; }
        public int Changed { get; init; }
        public int SkippedProtected { get; init; }
        public bool DryRun { get; init; }
        public string? Error { get; init; }
    }
}

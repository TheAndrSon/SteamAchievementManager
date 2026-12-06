using System.Diagnostics;
using System.IO;
using System.Text.Json;
using SAM.Core.Models;
using SAM.Core.Steam;

namespace SAM.Desktop.Services;

public sealed class AchievementReader
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly GameLibraryService _library;

    public AchievementReader(GameLibraryService library)
    {
        _library = library;
    }

    public async Task<GameAchievements?> ReadAsync(
        GameSummary game,
        string? apiKey,
        ulong steamId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<AchievementDefinition> definitions = await _library
            .GetDefinitionsAsync(apiKey, game.AppId, cancellationToken)
            .ConfigureAwait(false);
        if (definitions.Count == 0)
        {
            return null;
        }

        string workerPath = FindWorkerPath();
        string definitionsPath = Path.Combine(
            Path.GetTempPath(),
            $"sam-read-{game.AppId}-{Guid.NewGuid():N}.json");
        try
        {
            string json = JsonSerializer.Serialize(
                definitions.Select(d => new { d.Id, d.Permission }).ToList());
            await File.WriteAllTextAsync(definitionsPath, json, cancellationToken)
                .ConfigureAwait(false);

            var startInfo = new ProcessStartInfo(workerPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(workerPath)!,
            };
            foreach (string argument in new[]
                     {
                         "--appid", game.AppId.ToString(),
                         "--steamid", steamId.ToString(),
                         "--action", "read",
                         "--defs", definitionsPath,
                     })
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                throw new InvalidOperationException("Could not start SAM.Worker.exe.");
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
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(stderr) ? "Worker returned no result." : stderr.Trim());
            }

            WorkerResult? result = JsonSerializer.Deserialize<WorkerResult>(line, JsonOptions);
            if (result is null || !result.Success)
            {
                throw new InvalidOperationException(result?.Error ?? "Worker failed.");
            }

            var states = (result.Achievements ?? new List<WorkerAchievement>())
                .Select(a => new AchievementState(
                    a.Id,
                    a.IsAchieved,
                    a.UnlockTime > 0
                        ? DateTimeOffset.FromUnixTimeSeconds(a.UnlockTime).ToLocalTime()
                        : null))
                .ToList();
            return new GameAchievements(game.AppId, definitions, states);
        }
        finally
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

    private sealed class WorkerResult
    {
        public bool Success { get; init; }
        public string? Error { get; init; }
        public List<WorkerAchievement>? Achievements { get; init; }
    }

    private sealed class WorkerAchievement
    {
        public string Id { get; init; } = "";
        public bool IsAchieved { get; init; }
        public long UnlockTime { get; init; }
    }
}

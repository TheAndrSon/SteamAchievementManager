using System.Globalization;
using System.Text.Json;
using SAM.API;
using SAM.API.Callbacks;
using SAM.API.Types;
using SAM.Core.Models;
using SAM.Core.Steam;
using StatsCallback = SAM.API.Callbacks.UserStatsReceived;
using StatsReceived = SAM.API.Types.UserStatsReceived;

namespace SAM.Worker;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static int Main(string[] args)
    {
        WorkerArguments options;
        try
        {
            options = WorkerArguments.Parse(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 2;
        }

        try
        {
            WorkerResult result = Run(options);
            Console.Out.WriteLine(JsonSerializer.Serialize(result));
            return result.Success ? 0 : 1;
        }
        catch (Exception ex)
        {
            var result = new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = false,
                Error = ex.Message,
            };
            Console.Out.WriteLine(JsonSerializer.Serialize(result));
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    private static WorkerResult Run(WorkerArguments options)
    {
        List<AchievementDefinition> definitions = LoadDefinitions(options);
        if (options.Action is not ("reset" or "hold") && definitions.Count == 0)
        {
            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = false,
                Error = "No achievement definitions available for this app.",
            };
        }

        using var client = new Client();
        client.Initialize(options.AppId);

        StatsCallback callback = client.CreateAndRegisterCallback<StatsCallback>();
        var received = new TaskCompletionSource<StatsReceived>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        callback.OnRun += value => received.TrySetResult(value);

        CallHandle handle = client.SteamUserStats.RequestUserStats(options.SteamId);
        if (handle == CallHandle.Invalid)
        {
            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = false,
                Error = "RequestUserStats failed.",
            };
        }

        DateTime deadline = DateTime.UtcNow.AddSeconds(20);
        while (!received.Task.IsCompleted && DateTime.UtcNow < deadline)
        {
            client.RunCallbacks(false);
            Thread.Sleep(40);
        }

        if (!received.Task.IsCompleted)
        {
            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = false,
                Error = "Timed out waiting for UserStatsReceived.",
            };
        }

        StatsReceived stats = received.Task.Result;
        if (stats.Result != 1)
        {
            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = false,
                Error = $"Steam returned result {stats.Result} (usually means the game is not owned).",
            };
        }

        if (options.Action == "hold")
        {
            Console.Out.WriteLine(
                "{\"Action\":\"hold\",\"Success\":true,\"AppId\":" +
                options.AppId.ToString(CultureInfo.InvariantCulture) + "}");
            Console.Out.Flush();
            DateTime holdDeadline = options.Seconds > 0
                ? DateTime.UtcNow.AddSeconds(options.Seconds)
                : DateTime.MaxValue;
            DateTime parentCheck = DateTime.UtcNow.AddSeconds(1);
            while (DateTime.UtcNow < holdDeadline)
            {
                client.RunCallbacks(false);
                Thread.Sleep(100);
                if (options.ParentPid > 0 && DateTime.UtcNow >= parentCheck)
                {
                    parentCheck = DateTime.UtcNow.AddSeconds(1);
                    try
                    {
                        using var parent = System.Diagnostics.Process.GetProcessById(options.ParentPid);
                        if (parent.HasExited)
                        {
                            break;
                        }
                    }
                    catch
                    {
                        break;
                    }
                }
            }

            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = true,
                Total = definitions.Count,
            };
        }

        if (options.DryRun)
        {
            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = true,
                Total = definitions.Count,
                Changed = 0,
                SkippedProtected = definitions.Count(d => d.IsProtected),
                DryRun = true,
            };
        }

        if (options.Action == "read")
        {
            var achievements = new List<WorkerAchievement>(definitions.Count);
            foreach (AchievementDefinition definition in definitions)
            {
                if (client.SteamUserStats.GetAchievementAndUnlockTime(
                        definition.Id,
                        out bool isAchieved,
                        out uint unlockTime))
                {
                    achievements.Add(new WorkerAchievement
                    {
                        Id = definition.Id,
                        IsAchieved = isAchieved,
                        UnlockTime = unlockTime,
                    });
                }
            }

            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = true,
                Total = definitions.Count,
                Changed = 0,
                Achievements = achievements,
            };
        }

        int changed = 0;
        int skipped = 0;
        if (options.Action == "reset")
        {
            bool reset = client.SteamUserStats.ResetAllStats(true);
            if (!reset)
            {
                return new WorkerResult
                {
                    AppId = options.AppId,
                    Action = options.Action,
                    Success = false,
                    Error = "ResetAllStats failed.",
                };
            }

            changed = 1;
        }
        else
        {
            bool onlyMissing = options.Action == "unlock-missing";
            bool unlock = options.Action is "unlock" or "unlock-missing";
            foreach (AchievementDefinition definition in definitions)
            {
                if (definition.IsProtected)
                {
                    skipped++;
                    continue;
                }

                if (onlyMissing)
                {
                    if (!client.SteamUserStats.GetAchievement(definition.Id, out bool achieved))
                    {
                        continue;
                    }

                    if (achieved)
                    {
                        continue;
                    }
                }

                if (client.SteamUserStats.SetAchievement(definition.Id, unlock))
                {
                    changed++;
                }
            }
        }

        bool stored = client.SteamUserStats.StoreStats();
        if (!stored)
        {
            return new WorkerResult
            {
                AppId = options.AppId,
                Action = options.Action,
                Success = false,
                Total = definitions.Count,
                Changed = changed,
                SkippedProtected = skipped,
                Error = "StoreStats failed.",
            };
        }

        DateTime storeDeadline = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < storeDeadline)
        {
            client.RunCallbacks(false);
            Thread.Sleep(50);
        }

        return new WorkerResult
        {
            AppId = options.AppId,
            Action = options.Action,
            Success = true,
            Total = definitions.Count,
            Changed = changed,
            SkippedProtected = skipped,
        };
    }

    private static List<AchievementDefinition> LoadDefinitions(WorkerArguments options)
    {
        if (!string.IsNullOrWhiteSpace(options.DefinitionsPath) &&
            File.Exists(options.DefinitionsPath))
        {
            try
            {
                string json = File.ReadAllText(options.DefinitionsPath);
                return JsonSerializer.Deserialize<List<AchievementDefinition>>(json, JsonOptions)
                       ?? new List<AchievementDefinition>();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Could not read definitions: {ex.Message}");
            }
        }

        var local = new LocalSteam();
        return local.GetLocalAchievementDefinitions(options.AppId).ToList();
    }

    private sealed class WorkerArguments
    {
        public uint AppId { get; private init; }
        public ulong SteamId { get; private init; }
        public string Action { get; private init; } = "unlock";
        public bool DryRun { get; private init; }
        public string? DefinitionsPath { get; private init; }
        public int Seconds { get; private init; }
        public int ParentPid { get; private init; }

        public static WorkerArguments Parse(string[] args)
        {
            uint appId = 0;
            ulong steamId = 0;
            string action = "unlock";
            bool dryRun = false;
            string? definitions = null;
            int seconds = 0;
            int parentPid = 0;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--appid" when i + 1 < args.Length:
                        appId = uint.Parse(args[++i], CultureInfo.InvariantCulture);
                        break;
                    case "--steamid" when i + 1 < args.Length:
                        steamId = ulong.Parse(args[++i], CultureInfo.InvariantCulture);
                        break;
                    case "--action" when i + 1 < args.Length:
                        action = args[++i].ToLowerInvariant();
                        break;
                    case "--defs" when i + 1 < args.Length:
                        definitions = args[++i];
                        break;
                    case "--seconds" when i + 1 < args.Length:
                        seconds = int.Parse(args[++i], CultureInfo.InvariantCulture);
                        break;
                    case "--parent-pid" when i + 1 < args.Length:
                        parentPid = int.Parse(args[++i], CultureInfo.InvariantCulture);
                        break;
                    case "--dry-run":
                        dryRun = true;
                        break;
                    default:
                        throw new ArgumentException($"Unknown argument: {args[i]}");
                }
            }

            if (appId == 0)
            {
                throw new ArgumentException("--appid is required.");
            }

            if (steamId == 0)
            {
                throw new ArgumentException("--steamid is required.");
            }

            if (action is not ("unlock" or "lock" or "reset" or "read" or "unlock-missing" or "hold"))
            {
                throw new ArgumentException("--action must be unlock, lock, reset, read, unlock-missing or hold.");
            }

            return new WorkerArguments
            {
                AppId = appId,
                SteamId = steamId,
                Action = action,
                DryRun = dryRun,
                DefinitionsPath = definitions,
                Seconds = seconds,
                ParentPid = parentPid,
            };
        }
    }

    private sealed class WorkerResult
    {
        public uint AppId { get; init; }
        public string Action { get; init; } = "";
        public bool Success { get; init; }
        public int Total { get; init; }
        public int Changed { get; init; }
        public int SkippedProtected { get; init; }
        public bool DryRun { get; init; }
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


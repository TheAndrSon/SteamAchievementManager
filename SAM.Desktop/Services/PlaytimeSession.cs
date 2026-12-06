using System.Diagnostics;
using System.IO;

namespace SAM.Desktop.Services;

public static class WorkerPaths
{
    public static string Find()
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
}

/// <summary>
/// Keeps a Steam client pipe open for one app while its manager window is open.
/// This is what makes Steam count playtime, exactly like the original SAM.Game.exe.
/// </summary>
public sealed class PlaytimeSession : IDisposable
{
    private Process? _process;

    public bool IsRunning => _process is { HasExited: false };

    public bool Start(uint appId, ulong steamId)
    {
        try
        {
            string worker = WorkerPaths.Find();
            var startInfo = new ProcessStartInfo(worker)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(worker)!,
            };
            foreach (string argument in new[]
                     {
                         "--appid", appId.ToString(),
                         "--steamid", steamId.ToString(),
                         "--action", "hold",
                         "--parent-pid", Environment.ProcessId.ToString(),
                     })
            {
                startInfo.ArgumentList.Add(argument);
            }

            _process = Process.Start(startInfo);
            if (_process is not null)
            {
                _ = _process.StandardOutput.ReadToEndAsync();
                _ = _process.StandardError.ReadToEndAsync();
                return true;
            }
        }
        catch
        {
            _process?.Dispose();
            _process = null;
        }

        return false;
    }

    public void Dispose()
    {
        if (_process is null)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(true);
            }
        }
        catch
        {
            // ignored
        }

        _process.Dispose();
        _process = null;
    }
}

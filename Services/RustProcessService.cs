using System.Diagnostics;
using System.IO;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class RustProcessService
{
    private readonly string _enrichedPath;

    public RustProcessService()
    {
        _enrichedPath = BuildEnrichedPath();
    }

    public string EnrichedPath => _enrichedPath;

    private static string BuildEnrichedPath()
    {
        var machinePath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine) ?? string.Empty;
        var userPath = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? string.Empty;
        var currentPath = Environment.GetEnvironmentVariable("Path") ?? string.Empty;
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var extraDirs = new List<string>
        {
            @"C:\Program Files\WinGet\Links",
            @"C:\Program Files\RustTools",
            @"C:\Program Files\Alacritty",
            @"C:\Program Files\starship\bin",
            @"C:\Program Files\nu\bin",
            @"C:\Program Files\gitui\bin",
            Path.Combine(localAppData, "Programs", "Zed", "bin"),
            Path.Combine(localAppData, "Programs", "Zed"),
            Path.Combine(localAppData, "Apps", "bottom", "bin")
        };

        const string wingetPackagesDir = @"C:\Program Files\WinGet\Packages";
        if (Directory.Exists(wingetPackagesDir))
        {
            try
            {
                foreach (var pkgDir in Directory.EnumerateDirectories(wingetPackagesDir, "orf.gping*"))
                {
                    extraDirs.Add(pkgDir);
                }
            }
            catch
            {
                // Ignore enumeration errors
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<string>();

        void AddRange(string raw)
        {
            foreach (var entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (seen.Add(entry))
                {
                    parts.Add(entry);
                }
            }
        }

        AddRange(machinePath);
        AddRange(userPath);
        AddRange(currentPath);
        foreach (var dir in extraDirs)
        {
            if (seen.Add(dir))
            {
                parts.Add(dir);
            }
        }

        return string.Join(';', parts);
    }

    public string? ResolveExecutable(string toolName)
    {
        if (File.Exists(toolName))
            return toolName;

        var candidates = toolName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? new[] { toolName }
            : new[] { toolName + ".exe", toolName + ".cmd", toolName + ".bat", toolName };

        foreach (var dir in _enrichedPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var name in candidates)
            {
                try
                {
                    var full = Path.Combine(dir, name);
                    if (File.Exists(full))
                        return full;
                }
                catch
                {
                    // Ignore invalid path characters
                }
            }
        }

        return null;
    }

    public int CountAvailableTools(IEnumerable<string> toolNames)
    {
        return toolNames.Count(t => ResolveExecutable(t) is not null);
    }

    public string GetZedExecutablePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var direct = Path.Combine(localAppData, "Programs", "Zed", "Zed.exe");
        if (File.Exists(direct))
            return direct;

        return ResolveExecutable("zed") ?? direct;
    }

    public string GetAlacrittyExecutablePath()
    {
        const string defaultPath = @"C:\Program Files\Alacritty\alacritty.exe";
        if (File.Exists(defaultPath))
            return defaultPath;

        return ResolveExecutable("alacritty") ?? "alacritty";
    }

    public string GetAlacrittyConfigPath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "alacritty", "alacritty.toml");
    }

    public void OpenInZed(string filePath, int? lineNumber = null)
    {
        var zedExe = GetZedExecutablePath();
        var targetArg = lineNumber.HasValue && lineNumber.Value > 0
            ? $"\"{filePath}:{lineNumber.Value}\""
            : $"\"{filePath}\"";

        LaunchDetached(zedExe, targetArg);
    }

    public void OpenInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        if (File.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")
            {
                UseShellExecute = true
            });
        }
        else if (Directory.Exists(path))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"")
            {
                UseShellExecute = true
            });
        }
        else
        {
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parent}\"")
                {
                    UseShellExecute = true
                });
            }
        }
    }

    public void LaunchDetached(string executable, string arguments = "", string? workingDirectory = null)
    {
        var resolved = ResolveExecutable(executable) ?? executable;
        var psi = new ProcessStartInfo
        {
            FileName = resolved,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = !string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory)
                ? workingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        psi.Environment["PATH"] = _enrichedPath;
        Process.Start(psi);
    }

    public void LaunchInAlacritty(string toolCommand, params string[] arguments)
    {
        var alacritty = GetAlacrittyExecutablePath();
        var resolvedTool = ResolveExecutable(toolCommand) ?? toolCommand;

        var argBuilder = new StringBuilder();
        argBuilder.Append("-e \"");
        argBuilder.Append(resolvedTool);
        argBuilder.Append('"');

        foreach (var arg in arguments)
        {
            if (string.IsNullOrWhiteSpace(arg))
                continue;

            argBuilder.Append(' ');
            argBuilder.Append(arg.Contains(' ') ? $"\"{arg}\"" : arg);
        }

        LaunchDetached(alacritty, argBuilder.ToString());
    }

    public async Task<(int ExitCode, string StdOut, string StdErr)> RunCaptureAsync(
        string executable,
        IEnumerable<string> arguments,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var resolved = ResolveExecutable(executable) ?? executable;
        var psi = new ProcessStartInfo
        {
            FileName = resolved,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = !string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory)
                ? workingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        psi.Environment["PATH"] = _enrichedPath;

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        return (process.ExitCode, stdout, stderr);
    }

    public async Task<int> RunStreamingAsync(
        string executable,
        IEnumerable<string> arguments,
        Action<string> onLine,
        Action<string>? onErrorLine = null,
        string? workingDirectory = null,
        int maxLines = int.MaxValue,
        CancellationToken cancellationToken = default)
    {
        var resolved = ResolveExecutable(executable) ?? executable;
        var psi = new ProcessStartInfo
        {
            FileName = resolved,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = !string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory)
                ? workingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        psi.Environment["PATH"] = _enrichedPath;

        foreach (var arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        var linesRead = 0;

        var readOut = Task.Run(async () =>
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken);
                if (line is null)
                    break;

                onLine(line);
                linesRead++;
                if (linesRead >= maxLines)
                {
                    try
                    {
                        if (!process.HasExited)
                            process.Kill(entireProcessTree: true);
                    }
                    catch { }
                    break;
                }
            }
        }, cancellationToken);

        var readErr = Task.Run(async () =>
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardError.ReadLineAsync(cancellationToken);
                if (line is null)
                    break;

                onErrorLine?.Invoke(line);
            }
        }, cancellationToken);

        try
        {
            await Task.WhenAll(readOut, readErr, process.WaitForExitAsync(cancellationToken));
        }
        catch (OperationCanceledException)
        {
            return -1;
        }

        return process.HasExited ? process.ExitCode : -1;
    }

    public async Task<(int ExitCode, string Output)> RunShellCommandAsync(
        string commandLine,
        string? workingDirectory = null,
        CancellationToken cancellationToken = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = !string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory)
                ? workingDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };
        psi.Environment["PATH"] = _enrichedPath;
        psi.ArgumentList.Add("-NoLogo");
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add("[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; " + commandLine);

        using var process = new Process { StartInfo = psi };
        process.Start();

        using var reg = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        var sb = new StringBuilder();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;

        if (!string.IsNullOrWhiteSpace(stdout))
            sb.AppendLine(stdout.TrimEnd());
        if (!string.IsNullOrWhiteSpace(stderr))
            sb.AppendLine(stderr.TrimEnd());

        return (process.ExitCode, sb.ToString().TrimEnd());
    }
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace RustCommandCenter.Services;

public sealed class GitRepoInfo
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Branch { get; set; } = string.Empty;
    public int ChangedFilesCount { get; set; }
    public bool IsDirty { get; set; }
    public string LastCommitMessage { get; set; } = string.Empty;
    public string LastCommitRelativeTime { get; set; } = string.Empty;
    public string RemoteUrl { get; set; } = string.Empty;
}

public sealed class GitWorkspaceService
{
    private const int MaxScanDepth = 2;
    private const int MaxConcurrency = 6;
    private const int DiscoveryCommandTimeoutMs = 3000;
    private const int InteractiveCommandTimeoutMs = 30_000;

    private static readonly HashSet<string> SkippedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        "bin",
        "obj",
        ".venv",
        ".git"
    };

    private static IReadOnlyList<string> GetDefaultScanRoots()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.Combine(userProfile, ".gemini", "antigravity", "scratch"),
            @"C:\dev",
            Path.Combine(userProfile, "source", "repos"),
            Path.Combine(userProfile, "Projects")
        };
    }

    public async Task<List<GitRepoInfo>> DiscoverReposAsync(
        IEnumerable<string>? extraRoots = null,
        CancellationToken ct = default)
    {
        var roots = new List<string>(GetDefaultScanRoots());
        if (extraRoots is not null)
        {
            foreach (var root in extraRoots)
            {
                if (!string.IsNullOrWhiteSpace(root))
                    roots.Add(root.Trim());
            }
        }

        var repoPaths = await Task.Run(() => FindGitRepositories(roots, ct), ct).ConfigureAwait(false);
        if (repoPaths.Count == 0)
            return new List<GitRepoInfo>();

        var results = new ConcurrentBag<GitRepoInfo>();
        using var gate = new SemaphoreSlim(MaxConcurrency, MaxConcurrency);

        var tasks = repoPaths.Select(async repoPath =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var info = await InspectRepoAsync(repoPath, ct).ConfigureAwait(false);
                results.Add(info);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                results.Add(new GitRepoInfo
                {
                    Name = GetRepoDisplayName(repoPath),
                    Path = repoPath,
                    Branch = "unknown"
                });
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);

        return results
            .OrderByDescending(r => r.IsDirty)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<string> RunGitCommandAsync(
        string repoPath,
        string arguments,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
            return "Hata: Geçerli bir Git deposu yolu bulunamadı.";

        if (string.IsNullOrWhiteSpace(arguments))
            return "Hata: Git komutu boş olamaz.";

        var result = await ExecuteGitAsync(repoPath, arguments.Trim(), InteractiveCommandTimeoutMs, ct)
            .ConfigureAwait(false);

        if (result.TimedOut)
            return "Hata: Git komutu zaman aşımına uğradı.";

        if (result.StartFailed)
            return string.IsNullOrWhiteSpace(result.StdErr)
                ? "Hata: git çalıştırılamadı."
                : $"Hata: {result.StdErr.Trim()}";

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(result.StdOut))
            sb.Append(result.StdOut.TrimEnd());

        if (!string.IsNullOrWhiteSpace(result.StdErr))
        {
            if (sb.Length > 0)
                sb.AppendLine();
            sb.Append(result.StdErr.TrimEnd());
        }

        if (sb.Length == 0)
            return result.ExitCode == 0 ? "(Çıktı yok)" : $"Git çıkış kodu: {result.ExitCode}";

        return sb.ToString();
    }

    private static List<string> FindGitRepositories(IEnumerable<string> roots, CancellationToken ct)
    {
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var discovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawRoot in roots)
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(rawRoot))
                continue;

            string fullRoot;
            try
            {
                fullRoot = Path.GetFullPath(rawRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                continue;
            }

            if (!seenRoots.Add(fullRoot) || !Directory.Exists(fullRoot))
                continue;

            ScanDirectory(fullRoot, currentDepth: 0, discovered, ct);
        }

        return discovered.ToList();
    }

    private static void ScanDirectory(
        string directory,
        int currentDepth,
        HashSet<string> discovered,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        try
        {
            var gitMarker = Path.Combine(directory, ".git");
            if (Directory.Exists(gitMarker) || File.Exists(gitMarker))
            {
                discovered.Add(directory);
                return;
            }
        }
        catch
        {
            return;
        }

        if (currentDepth >= MaxScanDepth)
            return;

        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(directory);
        }
        catch
        {
            return;
        }

        foreach (var subDir in subDirs)
        {
            ct.ThrowIfCancellationRequested();

            var folderName = Path.GetFileName(subDir);
            if (string.IsNullOrEmpty(folderName) || SkippedDirectories.Contains(folderName))
                continue;

            ScanDirectory(subDir, currentDepth + 1, discovered, ct);
        }
    }

    private static async Task<GitRepoInfo> InspectRepoAsync(string repoPath, CancellationToken ct)
    {
        var branchResult = await ExecuteGitAsync(repoPath, "rev-parse --abbrev-ref HEAD", DiscoveryCommandTimeoutMs, ct)
            .ConfigureAwait(false);
        var branch = branchResult.ExitCode == 0 ? branchResult.StdOut.Trim() : string.Empty;
        if (string.Equals(branch, "HEAD", StringComparison.Ordinal))
        {
            var shaResult = await ExecuteGitAsync(repoPath, "rev-parse --short HEAD", DiscoveryCommandTimeoutMs, ct)
                .ConfigureAwait(false);
            var sha = shaResult.ExitCode == 0 ? shaResult.StdOut.Trim() : string.Empty;
            branch = string.IsNullOrEmpty(sha) ? "detached" : $"detached@{sha}";
        }
        else if (string.IsNullOrEmpty(branch))
        {
            branch = "unknown";
        }

        var statusResult = await ExecuteGitAsync(repoPath, "status --porcelain", DiscoveryCommandTimeoutMs, ct)
            .ConfigureAwait(false);
        var changedCount = 0;
        if (statusResult.ExitCode == 0 && !string.IsNullOrEmpty(statusResult.StdOut))
        {
            using var reader = new StringReader(statusResult.StdOut);
            while (reader.ReadLine() is { } line)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    changedCount++;
            }
        }

        var logResult = await ExecuteGitAsync(repoPath, "log -1 --format=%s%x1F%cr", DiscoveryCommandTimeoutMs, ct)
            .ConfigureAwait(false);
        var lastCommitMessage = string.Empty;
        var lastCommitRelativeTime = string.Empty;
        if (logResult.ExitCode == 0 && !string.IsNullOrWhiteSpace(logResult.StdOut))
        {
            var raw = logResult.StdOut.Trim();
            var separatorIndex = raw.IndexOf('\x1F');
            if (separatorIndex >= 0)
            {
                lastCommitMessage = raw[..separatorIndex].Trim();
                lastCommitRelativeTime = raw[(separatorIndex + 1)..].Trim();
            }
            else
            {
                lastCommitMessage = raw;
            }
        }

        var remoteResult = await ExecuteGitAsync(repoPath, "remote get-url origin", DiscoveryCommandTimeoutMs, ct)
            .ConfigureAwait(false);
        var remoteUrl = remoteResult.ExitCode == 0 ? remoteResult.StdOut.Trim() : string.Empty;

        return new GitRepoInfo
        {
            Name = GetRepoDisplayName(repoPath),
            Path = repoPath,
            Branch = branch,
            ChangedFilesCount = changedCount,
            IsDirty = changedCount > 0,
            LastCommitMessage = lastCommitMessage,
            LastCommitRelativeTime = lastCommitRelativeTime,
            RemoteUrl = remoteUrl
        };
    }

    private static string GetRepoDisplayName(string repoPath)
    {
        var name = Path.GetFileName(repoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrEmpty(name) ? repoPath : name;
    }

    private static async Task<GitExecResult> ExecuteGitAsync(
        string workingDirectory,
        string arguments,
        int timeoutMs,
        CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
                return new GitExecResult(-1, string.Empty, "git işlemi başlatılamadı.", TimedOut: false, StartFailed: true);
        }
        catch (Exception ex)
        {
            return new GitExecResult(-1, string.Empty, ex.Message, TimedOut: false, StartFailed: true);
        }

        using var timeoutCts = new CancellationTokenSource(timeoutMs);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);

        var stdoutTask = process.StandardOutput.ReadToEndAsync(linkedCts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(linkedCts.Token);

        try
        {
            await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            return new GitExecResult(process.ExitCode, stdout, stderr, TimedOut: false, StartFailed: false);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            TryKillProcess(process);
            return new GitExecResult(-1, string.Empty, "Timeout", TimedOut: true, StartFailed: false);
        }
        catch (OperationCanceledException)
        {
            TryKillProcess(process);
            throw;
        }
        catch (Exception ex)
        {
            TryKillProcess(process);
            return new GitExecResult(-1, string.Empty, ex.Message, TimedOut: false, StartFailed: false);
        }
    }

    private static void TryKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // Ignore cleanup failures
        }
    }

    private readonly record struct GitExecResult(
        int ExitCode,
        string StdOut,
        string StdErr,
        bool TimedOut,
        bool StartFailed);
}

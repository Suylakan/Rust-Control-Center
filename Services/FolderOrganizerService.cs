using System.IO;
using System.IO.Compression;
using Microsoft.VisualBasic.FileIO;

namespace RustCommandCenter.Services;

public sealed class OrganizerRuleResult
{
    public int MovedImages { get; set; }
    public int ExtractedArchives { get; set; }
    public int RecycledOldInstallers { get; set; }
    public List<string> Logs { get; set; } = new();
}

public sealed class FolderOrganizerService : IDisposable
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".heic", ".tiff"
    };

    private static readonly HashSet<string> InstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi"
    };

    private readonly object _watchSync = new();
    private FileSystemWatcher? _watcher;
    private System.Threading.Timer? _debounceTimer;
    private CancellationTokenSource? _watchCts;

    private string? _watchedFolder;
    private bool _watchMoveImages;
    private bool _watchExtractZips;
    private bool _watchRecycleOldInstallers;
    private bool _watchDryRun;

    public bool IsWatching
    {
        get
        {
            lock (_watchSync)
            {
                return _watcher is not null;
            }
        }
    }

    public string? WatchedFolderPath
    {
        get
        {
            lock (_watchSync)
            {
                return _watchedFolder;
            }
        }
    }

    public event Action<OrganizerRuleResult>? FolderOrganized;

    public Task<OrganizerRuleResult> OrganizeFolderAsync(
        string folderPath,
        bool moveImagesToPictures,
        bool extractZips,
        bool recycleOldInstallersOver30Days,
        bool dryRun = false,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var result = new OrganizerRuleResult();

            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            {
                result.Logs.Add($"Klasör bulunamadı: {folderPath}");
                return result;
            }

            var picturesFolder = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var cutoffUtc = DateTime.UtcNow.AddDays(-30);
            var prefix = dryRun ? "[Önizleme] " : string.Empty;

            string[] files;
            try
            {
                files = Directory.GetFiles(folderPath, "*", System.IO.SearchOption.TopDirectoryOnly);
            }
            catch (Exception ex)
            {
                result.Logs.Add($"Klasör taranamadı: {ex.Message}");
                return result;
            }

            foreach (var filePath in files)
            {
                ct.ThrowIfCancellationRequested();

                var fileName = Path.GetFileName(filePath);
                var ext = Path.GetExtension(filePath);
                if (string.IsNullOrEmpty(ext))
                    continue;

                if (moveImagesToPictures && ImageExtensions.Contains(ext))
                {
                    if (string.IsNullOrWhiteSpace(picturesFolder))
                    {
                        result.Logs.Add($"Resimler klasörü çözümlenemedi, atlandı: {fileName}");
                        continue;
                    }

                    if (string.Equals(
                            Path.GetFullPath(folderPath).TrimEnd(Path.DirectorySeparatorChar),
                            Path.GetFullPath(picturesFolder).TrimEnd(Path.DirectorySeparatorChar),
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    try
                    {
                        var destination = GetUniqueFilePath(picturesFolder, fileName);
                        if (!dryRun)
                        {
                            Directory.CreateDirectory(picturesFolder);
                            File.Move(filePath, destination);
                        }

                        result.MovedImages++;
                        result.Logs.Add($"{prefix}Görsel taşındı: {fileName} -> {Path.GetFileName(destination)}");
                    }
                    catch (Exception ex)
                    {
                        result.Logs.Add($"Görsel taşınamadı ({fileName}): {ex.Message}");
                    }

                    continue;
                }

                if (extractZips && ext.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var baseName = Path.GetFileNameWithoutExtension(filePath);
                        var targetDir = GetUniqueDirectoryPath(folderPath, baseName);

                        if (!dryRun)
                        {
                            ExtractZipSafely(filePath, targetDir);
                        }

                        result.ExtractedArchives++;
                        result.Logs.Add($"{prefix}Arşiv çıkarıldı: {fileName} -> {Path.GetFileName(targetDir)}\\");
                    }
                    catch (Exception ex)
                    {
                        result.Logs.Add($"Arşiv çıkarılamadı ({fileName}): {ex.Message}");
                    }

                    continue;
                }

                if (recycleOldInstallersOver30Days && InstallerExtensions.Contains(ext))
                {
                    try
                    {
                        var lastWriteUtc = File.GetLastWriteTimeUtc(filePath);
                        if (lastWriteUtc < cutoffUtc)
                        {
                            if (!dryRun)
                            {
                                FileSystem.DeleteFile(
                                    filePath,
                                    UIOption.OnlyErrorDialogs,
                                    RecycleOption.SendToRecycleBin);
                            }

                            result.RecycledOldInstallers++;
                            result.Logs.Add($"{prefix}Eski kurulum dosyası Geri Dönüşüm Kutusu'na gönderildi: {fileName}");
                        }
                    }
                    catch (Exception ex)
                    {
                        result.Logs.Add($"Kurulum dosyası geri dönüşüme gönderilemedi ({fileName}): {ex.Message}");
                    }
                }
            }

            if (result.Logs.Count == 0)
            {
                result.Logs.Add($"{prefix}Kurala uyan dosya bulunamadı.");
            }

            return result;
        }, ct);
    }

    public void StartWatching(
        string folderPath,
        bool moveImagesToPictures,
        bool extractZips,
        bool recycleOldInstallersOver30Days,
        bool dryRun = false)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            throw new DirectoryNotFoundException($"İzlenecek klasör bulunamadı: {folderPath}");

        lock (_watchSync)
        {
            StopWatchingInternal();

            _watchedFolder = folderPath;
            _watchMoveImages = moveImagesToPictures;
            _watchExtractZips = extractZips;
            _watchRecycleOldInstallers = recycleOldInstallersOver30Days;
            _watchDryRun = dryRun;
            _watchCts = new CancellationTokenSource();

            _debounceTimer = new System.Threading.Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);

            var watcher = new FileSystemWatcher(folderPath)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };

            watcher.Created += OnFileChanged;
            watcher.Renamed += OnFileChanged;
            _watcher = watcher;
        }
    }

    public void StopWatching()
    {
        lock (_watchSync)
        {
            StopWatchingInternal();
        }
    }

    public void Dispose()
    {
        StopWatching();
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        lock (_watchSync)
        {
            _debounceTimer?.Change(1500, Timeout.Infinite);
        }
    }

    private async void OnDebounceElapsed(object? state)
    {
        string? folder;
        bool moveImages;
        bool extractZips;
        bool recycleOld;
        bool dryRun;
        CancellationToken ct;

        lock (_watchSync)
        {
            if (_watcher is null || _watchCts is null || string.IsNullOrWhiteSpace(_watchedFolder))
                return;

            folder = _watchedFolder;
            moveImages = _watchMoveImages;
            extractZips = _watchExtractZips;
            recycleOld = _watchRecycleOldInstallers;
            dryRun = _watchDryRun;
            ct = _watchCts.Token;
        }

        try
        {
            var result = await OrganizeFolderAsync(folder, moveImages, extractZips, recycleOld, dryRun, ct)
                .ConfigureAwait(false);
            if (result.MovedImages > 0 || result.ExtractedArchives > 0 || result.RecycledOldInstallers > 0)
            {
                FolderOrganized?.Invoke(result);
            }
        }
        catch (OperationCanceledException)
        {
            // Watcher stopped.
        }
        catch
        {
            // Ignore transient file-lock errors during live watch.
        }
    }

    private void StopWatchingInternal()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Created -= OnFileChanged;
            _watcher.Renamed -= OnFileChanged;
            _watcher.Dispose();
            _watcher = null;
        }

        _debounceTimer?.Dispose();
        _debounceTimer = null;

        if (_watchCts is not null)
        {
            _watchCts.Cancel();
            _watchCts.Dispose();
            _watchCts = null;
        }

        _watchedFolder = null;
    }

    private static void ExtractZipSafely(string zipPath, string destinationDirectory)
    {
        var fullDestRoot = Path.GetFullPath(destinationDirectory);
        if (!fullDestRoot.EndsWith(Path.DirectorySeparatorChar))
            fullDestRoot += Path.DirectorySeparatorChar;

        // Validate entries first to guard against Zip Slip path traversal.
        using (var archive = ZipFile.OpenRead(zipPath))
        {
            foreach (var entry in archive.Entries)
            {
                var fullEntryPath = Path.GetFullPath(Path.Combine(fullDestRoot, entry.FullName));
                if (!fullEntryPath.StartsWith(fullDestRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Güvensiz arşiv yolu engellendi: {entry.FullName}");
                }
            }
        }

        Directory.CreateDirectory(destinationDirectory);
        ZipFile.ExtractToDirectory(zipPath, destinationDirectory, overwriteFiles: true);
    }

    private static string GetUniqueFilePath(string directory, string fileName)
    {
        var candidate = Path.Combine(directory, fileName);
        if (!File.Exists(candidate))
            return candidate;

        var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var counter = 1;

        while (true)
        {
            candidate = Path.Combine(directory, $"{nameWithoutExt} ({counter}){ext}");
            if (!File.Exists(candidate))
                return candidate;
            counter++;
        }
    }

    private static string GetUniqueDirectoryPath(string parentDirectory, string baseName)
    {
        var safeName = string.IsNullOrWhiteSpace(baseName) ? "Archive" : baseName;
        var candidate = Path.Combine(parentDirectory, safeName);
        if (!Directory.Exists(candidate))
            return candidate;

        var counter = 1;
        while (true)
        {
            candidate = Path.Combine(parentDirectory, $"{safeName} ({counter})");
            if (!Directory.Exists(candidate))
                return candidate;
            counter++;
        }
    }
}

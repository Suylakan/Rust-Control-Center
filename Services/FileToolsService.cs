using System.IO;
using System.Security.Cryptography;
using Microsoft.VisualBasic.FileIO;

namespace RustCommandCenter.Services;

public sealed class DuplicateFileEntry
{
    public string FullPath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string DirectoryPath { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public DateTime LastWriteTime { get; set; }
    public bool IsOriginal { get; set; }
    public bool IsSelected { get; set; }
    public string GroupHashShort { get; set; } = string.Empty;
    public string RoleLabel => IsOriginal ? "Orijinal" : "Kopya";
    public string SizeDisplay => FileToolsService.FormatFileSize(FileSizeBytes);
    public string ModifiedDisplay => LastWriteTime.ToString("yyyy-MM-dd HH:mm");
}

public sealed class DuplicateGroup
{
    public string Hash { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
    public List<DuplicateFileEntry> Files { get; set; } = new();
    public long WastedBytes => Files.Count > 1 ? FileSizeBytes * (Files.Count - 1) : 0;
}

public sealed class RenamePreviewItem
{
    public string OriginalPath { get; set; } = string.Empty;
    public string OriginalName { get; set; } = string.Empty;
    public string NewName { get; set; } = string.Empty;
    public bool HasChange { get; set; }
    public bool HasConflict { get; set; }
    public string StatusText => HasConflict ? "Çakışma" : (HasChange ? "Değişecek" : "Aynı");
}

public sealed class FileToolsService
{
    public Task<List<DuplicateGroup>> FindDuplicatesAsync(
        string rootFolder,
        long minSizeBytes = 1024,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();

            if (string.IsNullOrWhiteSpace(rootFolder) || !Directory.Exists(rootFolder))
                return new List<DuplicateGroup>();

            var effectiveMinSize = Math.Max(1L, minSizeBytes);

            // Stage 1: Fast size-based grouping
            var sizeGroups = new Dictionary<long, List<FileInfo>>();
            var pendingDirs = new Stack<string>();
            pendingDirs.Push(rootFolder);

            while (pendingDirs.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var currentDir = pendingDirs.Pop();

                try
                {
                    foreach (var filePath in Directory.EnumerateFiles(currentDir))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var fi = new FileInfo(filePath);
                            if ((fi.Attributes & FileAttributes.ReparsePoint) != 0)
                                continue;

                            var len = fi.Length;
                            if (len < effectiveMinSize)
                                continue;

                            if (!sizeGroups.TryGetValue(len, out var bucket))
                            {
                                bucket = new List<FileInfo>();
                                sizeGroups[len] = bucket;
                            }

                            bucket.Add(fi);
                        }
                        catch
                        {
                            // Skip inaccessible or transient files
                        }
                    }
                }
                catch
                {
                    // Skip unreadable directory
                }

                try
                {
                    foreach (var subDir in Directory.EnumerateDirectories(currentDir))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            var di = new DirectoryInfo(subDir);
                            if ((di.Attributes & FileAttributes.ReparsePoint) != 0)
                                continue;

                            pendingDirs.Push(subDir);
                        }
                        catch
                        {
                            // Skip inaccessible subdirectory
                        }
                    }
                }
                catch
                {
                    // Skip unreadable subdirectories
                }
            }

            // Stage 2: SHA-256 only for exact size-collision groups
            var duplicateGroups = new List<DuplicateGroup>();

            foreach (var (size, candidates) in sizeGroups)
            {
                ct.ThrowIfCancellationRequested();
                if (candidates.Count < 2)
                    continue;

                var byHash = new Dictionary<string, List<FileInfo>>(StringComparer.OrdinalIgnoreCase);

                foreach (var fi in candidates)
                {
                    ct.ThrowIfCancellationRequested();
                    var hash = TryComputeSha256(fi.FullName, ct);
                    if (string.IsNullOrEmpty(hash))
                        continue;

                    if (!byHash.TryGetValue(hash, out var hashBucket))
                    {
                        hashBucket = new List<FileInfo>();
                        byHash[hash] = hashBucket;
                    }

                    hashBucket.Add(fi);
                }

                foreach (var (hash, matchedFiles) in byHash)
                {
                    if (matchedFiles.Count < 2)
                        continue;

                    var ordered = matchedFiles
                        .OrderBy(f => f.LastWriteTimeUtc)
                        .ThenBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var shortHash = hash.Length >= 8 ? hash[..8] : hash;
                    var entries = new List<DuplicateFileEntry>(ordered.Count);

                    for (var i = 0; i < ordered.Count; i++)
                    {
                        var f = ordered[i];
                        var isOriginal = i == 0;
                        entries.Add(new DuplicateFileEntry
                        {
                            FullPath = f.FullName,
                            FileName = f.Name,
                            DirectoryPath = f.DirectoryName ?? string.Empty,
                            FileSizeBytes = size,
                            LastWriteTime = f.LastWriteTime,
                            IsOriginal = isOriginal,
                            IsSelected = !isOriginal,
                            GroupHashShort = shortHash
                        });
                    }

                    duplicateGroups.Add(new DuplicateGroup
                    {
                        Hash = hash,
                        FileSizeBytes = size,
                        Files = entries
                    });
                }
            }

            return duplicateGroups
                .OrderByDescending(g => g.WastedBytes)
                .ThenByDescending(g => g.FileSizeBytes)
                .ToList();
        }, ct);
    }

    public (int Moved, int Failed, List<string> Errors) MoveToRecycleBin(IEnumerable<string> paths)
    {
        var moved = 0;
        var failed = 0;
        var errors = new List<string>();

        if (paths is null)
            return (0, 0, errors);

        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
                continue;

            try
            {
                if (!File.Exists(rawPath))
                {
                    failed++;
                    errors.Add($"Dosya bulunamadı: {Path.GetFileName(rawPath)}");
                    continue;
                }

                FileSystem.DeleteFile(
                    rawPath,
                    UIOption.OnlyErrorDialogs,
                    RecycleOption.SendToRecycleBin);
                moved++;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{Path.GetFileName(rawPath)}: {ex.Message}");
            }
        }

        return (moved, failed, errors);
    }

    public List<RenamePreviewItem> PreviewBulkRename(
        string folder,
        string extensionFilter,
        string findText,
        string replaceText,
        string prefix,
        string suffix,
        bool addSequence)
    {
        var items = new List<RenamePreviewItem>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return items;

        var allowedExtensions = ParseExtensionFilter(extensionFilter);
        var invalidChars = Path.GetInvalidFileNameChars();
        var safePrefix = prefix ?? string.Empty;
        var safeSuffix = suffix ?? string.Empty;
        var safeReplace = replaceText ?? string.Empty;

        List<string> allFiles;
        try
        {
            allFiles = Directory.EnumerateFiles(folder)
                .OrderBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return items;
        }

        var existingNamesInFolder = new HashSet<string>(
            allFiles.Select(p => Path.GetFileName(p)),
            StringComparer.OrdinalIgnoreCase);

        var filteredFiles = allowedExtensions.Count == 0
            ? allFiles
            : allFiles.Where(p => allowedExtensions.Contains(Path.GetExtension(p))).ToList();

        var sequence = 1;
        foreach (var filePath in filteredFiles)
        {
            var originalName = Path.GetFileName(filePath);
            var ext = Path.GetExtension(originalName);
            var baseName = Path.GetFileNameWithoutExtension(originalName);

            var updatedBase = baseName;
            if (!string.IsNullOrEmpty(findText))
            {
                updatedBase = updatedBase.Replace(findText, safeReplace, StringComparison.OrdinalIgnoreCase);
            }

            updatedBase = $"{safePrefix}{updatedBase}{safeSuffix}";

            if (addSequence)
            {
                updatedBase = string.IsNullOrEmpty(updatedBase)
                    ? $"{sequence:000}"
                    : $"{updatedBase}_{sequence:000}";
            }

            sequence++;

            var newName = $"{updatedBase}{ext}";
            var hasInvalid = string.IsNullOrWhiteSpace(updatedBase) || newName.IndexOfAny(invalidChars) >= 0;
            var hasChange = !string.Equals(originalName, newName, StringComparison.Ordinal);

            items.Add(new RenamePreviewItem
            {
                OriginalPath = filePath,
                OriginalName = originalName,
                NewName = newName,
                HasChange = hasChange,
                HasConflict = hasInvalid
            });
        }

        // Detect collisions among target names (case-insensitive for Windows filesystem)
        var targetCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            targetCounts.TryGetValue(item.NewName, out var count);
            targetCounts[item.NewName] = count + 1;
        }

        var sourceNamesBeingRenamed = new HashSet<string>(
            items.Where(i => i.HasChange).Select(i => i.OriginalName),
            StringComparer.OrdinalIgnoreCase);

        foreach (var item in items)
        {
            if (targetCounts.TryGetValue(item.NewName, out var count) && count > 1)
            {
                item.HasConflict = true;
                continue;
            }

            if (item.HasChange &&
                !string.Equals(item.OriginalName, item.NewName, StringComparison.OrdinalIgnoreCase) &&
                existingNamesInFolder.Contains(item.NewName) &&
                !sourceNamesBeingRenamed.Contains(item.NewName))
            {
                item.HasConflict = true;
            }
        }

        return items;
    }

    public (int Renamed, int Failed, List<string> Errors) ApplyBulkRename(IEnumerable<RenamePreviewItem> items)
    {
        var renamed = 0;
        var failed = 0;
        var errors = new List<string>();

        if (items is null)
            return (0, 0, errors);

        var actionable = items.Where(i => i.HasChange && !i.HasConflict).ToList();
        if (actionable.Count == 0)
            return (0, 0, errors);

        // Two-phase rename via unique temporary names to avoid chain/case-only collisions safely
        var staged = new List<(string TempPath, string TargetPath, string DisplayName)>();

        foreach (var item in actionable)
        {
            try
            {
                var dir = Path.GetDirectoryName(item.OriginalPath);
                if (string.IsNullOrWhiteSpace(dir) || !File.Exists(item.OriginalPath))
                {
                    failed++;
                    errors.Add($"Kaynak dosya bulunamadı: {item.OriginalName}");
                    continue;
                }

                var targetPath = Path.Combine(dir, item.NewName);
                var tempPath = Path.Combine(dir, $".rcc_tmp_{Guid.NewGuid():N}_{item.NewName}");
                File.Move(item.OriginalPath, tempPath);
                staged.Add((tempPath, targetPath, item.OriginalName));
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{item.OriginalName}: {ex.Message}");
            }
        }

        foreach (var (tempPath, targetPath, displayName) in staged)
        {
            try
            {
                File.Move(tempPath, targetPath);
                renamed++;
            }
            catch (Exception ex)
            {
                failed++;
                errors.Add($"{displayName} → {Path.GetFileName(targetPath)}: {ex.Message}");
                // Best-effort rollback if target move failed
                try
                {
                    var originalFallback = Path.Combine(Path.GetDirectoryName(tempPath) ?? string.Empty, displayName);
                    if (File.Exists(tempPath) && !File.Exists(originalFallback))
                    {
                        File.Move(tempPath, originalFallback);
                    }
                }
                catch
                {
                    // Ignore rollback error
                }
            }
        }

        return (renamed, failed, errors);
    }

    public static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        if (bytes < 1024L * 1024L)
            return $"{bytes / 1024d:0.0} KB";
        if (bytes < 1024L * 1024L * 1024L)
            return $"{bytes / (1024d * 1024d):0.00} MB";
        return $"{bytes / (1024d * 1024d * 1024d):0.00} GB";
    }

    private static string? TryComputeSha256(string filePath, CancellationToken ct)
    {
        try
        {
            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite,
                bufferSize: 65536);

            using var sha256 = SHA256.Create();
            var buffer = new byte[65536];
            int bytesRead;
            while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                ct.ThrowIfCancellationRequested();
                sha256.TransformBlock(buffer, 0, bytesRead, null, 0);
            }

            sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            return sha256.Hash is not null ? Convert.ToHexString(sha256.Hash) : null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static HashSet<string> ParseExtensionFilter(string? filter)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(filter))
            return result;

        var trimmed = filter.Trim();
        if (trimmed is "*" or "*.*")
            return result;

        var parts = trimmed.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in parts)
        {
            var token = raw.Trim().TrimStart('*');
            if (string.IsNullOrWhiteSpace(token) || token == ".")
                continue;

            if (!token.StartsWith('.'))
                token = "." + token;

            result.Add(token);
        }

        return result;
    }
}

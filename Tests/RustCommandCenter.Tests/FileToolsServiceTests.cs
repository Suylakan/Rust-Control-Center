using System.IO;
using System.Text;
using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class FileToolsServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FileToolsService _service = new();

    public FileToolsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "RustCommandCenterFileToolsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors on temp folder
        }
    }

    [Fact]
    public async Task FindDuplicatesAsync_FindsTwoIdenticalFiles_AndExcludesUniqueFile()
    {
        var duplicatePayload = Encoding.UTF8.GetBytes(new string('A', 2048));
        var uniquePayload = Encoding.UTF8.GetBytes(new string('B', 2048));

        var file1 = Path.Combine(_tempDir, "copy_first.bin");
        var subDir = Path.Combine(_tempDir, "nested");
        Directory.CreateDirectory(subDir);
        var file2 = Path.Combine(subDir, "copy_second.bin");
        var uniqueFile = Path.Combine(_tempDir, "unique.bin");

        await File.WriteAllBytesAsync(file1, duplicatePayload);
        await File.WriteAllBytesAsync(file2, duplicatePayload);
        await File.WriteAllBytesAsync(uniqueFile, uniquePayload);

        // Ensure deterministic original vs duplicate ordering by LastWriteTimeUtc
        File.SetLastWriteTimeUtc(file1, new DateTime(2025, 1, 1, 10, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(file2, new DateTime(2025, 1, 2, 10, 0, 0, DateTimeKind.Utc));

        var groups = await _service.FindDuplicatesAsync(_tempDir, minSizeBytes: 1024);

        var group = Assert.Single(groups);
        Assert.Equal(2, group.Files.Count);
        Assert.Equal(2048, group.FileSizeBytes);
        Assert.Equal(2048, group.WastedBytes);
        Assert.False(string.IsNullOrWhiteSpace(group.Hash));

        var original = Assert.Single(group.Files, f => f.IsOriginal);
        var duplicate = Assert.Single(group.Files, f => !f.IsOriginal);

        Assert.Equal(file1, original.FullPath);
        Assert.False(original.IsSelected);
        Assert.Equal(file2, duplicate.FullPath);
        Assert.True(duplicate.IsSelected);
        Assert.DoesNotContain(group.Files, f => string.Equals(f.FullPath, uniqueFile, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PreviewAndApplyBulkRename_AppliesPrefixFindReplaceAndSequence()
    {
        var fileA = Path.Combine(_tempDir, "draft_alpha.txt");
        var fileB = Path.Combine(_tempDir, "draft_beta.txt");
        var ignored = Path.Combine(_tempDir, "draft_ignore.log");

        File.WriteAllText(fileA, "a");
        File.WriteAllText(fileB, "b");
        File.WriteAllText(ignored, "log");

        var preview = _service.PreviewBulkRename(
            folder: _tempDir,
            extensionFilter: ".txt",
            findText: "draft_",
            replaceText: "final_",
            prefix: "v1_",
            suffix: "",
            addSequence: true);

        Assert.Equal(2, preview.Count);
        Assert.All(preview, item =>
        {
            Assert.True(item.HasChange);
            Assert.False(item.HasConflict);
        });

        Assert.Equal("draft_alpha.txt", preview[0].OriginalName);
        Assert.Equal("v1_final_alpha_001.txt", preview[0].NewName);
        Assert.Equal("draft_beta.txt", preview[1].OriginalName);
        Assert.Equal("v1_final_beta_002.txt", preview[1].NewName);

        var (renamed, failed, errors) = _service.ApplyBulkRename(preview);

        Assert.Equal(2, renamed);
        Assert.Equal(0, failed);
        Assert.Empty(errors);

        Assert.True(File.Exists(Path.Combine(_tempDir, "v1_final_alpha_001.txt")));
        Assert.True(File.Exists(Path.Combine(_tempDir, "v1_final_beta_002.txt")));
        Assert.False(File.Exists(fileA));
        Assert.False(File.Exists(fileB));
        Assert.True(File.Exists(ignored));
    }

    [Fact]
    public void PreviewBulkRename_DetectsTargetCollisions_AndApplySkipsConflicts()
    {
        var file1 = Path.Combine(_tempDir, "item_a.txt");
        var file2 = Path.Combine(_tempDir, "item_b.txt");
        File.WriteAllText(file1, "1");
        File.WriteAllText(file2, "2");

        // Replacing "a" and "b" won't collide, so test colliding target via find/replace:
        // item_a.txt -> item_b.txt collides with existing item_b.txt (which stays item_b.txt)
        var preview = _service.PreviewBulkRename(
            folder: _tempDir,
            extensionFilter: ".txt",
            findText: "_a",
            replaceText: "_b",
            prefix: "",
            suffix: "",
            addSequence: false);

        Assert.Equal(2, preview.Count);
        Assert.All(preview, item => Assert.True(item.HasConflict));

        var (renamed, failed, errors) = _service.ApplyBulkRename(preview);

        Assert.Equal(0, renamed);
        Assert.Equal(0, failed);
        Assert.Empty(errors);
        Assert.True(File.Exists(file1));
        Assert.True(File.Exists(file2));
    }
}

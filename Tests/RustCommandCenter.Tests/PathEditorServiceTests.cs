using System.Text.Json;
using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class PathEditorServiceTests
{
    [Fact]
    public void GetPathEntries_ReadsUserPathWithSequentialIndices()
    {
        var service = new PathEditorService();
        var entries = service.GetPathEntries(EnvironmentVariableTarget.User);

        Assert.NotNull(entries);
        for (var i = 0; i < entries.Count; i++)
        {
            Assert.Equal(i, entries[i].Index);
            Assert.False(string.IsNullOrWhiteSpace(entries[i].Path));
        }

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            service.GetPathEntries(EnvironmentVariableTarget.Process));
    }

    [Fact]
    public void ExportBackupJson_ProducesValidJsonWithUserAndMachineArrays()
    {
        var service = new PathEditorService();
        var json = service.ExportBackupJson();

        Assert.False(string.IsNullOrWhiteSpace(json));
        using var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("ExportedAtUtc", out _));
        Assert.True(doc.RootElement.TryGetProperty("UserEntries", out var userProp));
        Assert.Equal(JsonValueKind.Array, userProp.ValueKind);
        Assert.True(doc.RootElement.TryGetProperty("MachineEntries", out var machineProp));
        Assert.Equal(JsonValueKind.Array, machineProp.ValueKind);
        Assert.True(machineProp.GetArrayLength() > 0);
    }
}

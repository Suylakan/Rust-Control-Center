using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class ClipboardHistoryServiceTests
{
    [Fact]
    public void AddOrPromoteEntry_IgnoresNullOrWhitespace()
    {
        var svc = new ClipboardHistoryService();
        svc.AddOrPromoteEntry("");
        svc.AddOrPromoteEntry("   \t\r\n  ");

        Assert.Equal(0, svc.Count);
        Assert.Empty(svc.GetEntries());
    }

    [Fact]
    public void AddOrPromoteEntry_DeduplicatesAndPromotesExistingEntryToTop()
    {
        var svc = new ClipboardHistoryService();
        svc.AddOrPromoteEntry("alpha");
        Thread.Sleep(5);
        svc.AddOrPromoteEntry("beta");
        Thread.Sleep(5);
        svc.AddOrPromoteEntry("alpha");

        var entries = svc.GetEntries();
        Assert.Equal(2, svc.Count);
        Assert.Equal("alpha", entries[0].Text);
        Assert.Equal("beta", entries[1].Text);
    }

    [Fact]
    public void TogglePin_KeepsPinnedEntryAboveNewerUnpinnedEntries()
    {
        var svc = new ClipboardHistoryService();
        svc.AddOrPromoteEntry("first-pinned");
        var first = svc.GetEntries()[0];
        Assert.False(first.IsPinned);
        Assert.Equal("Sabitle", first.PinButtonLabel);

        svc.TogglePin(first);
        Assert.True(first.IsPinned);
        Assert.Equal("📌 Sabitli", first.PinButtonLabel);

        Thread.Sleep(5);
        svc.AddOrPromoteEntry("second-newer");

        var entries = svc.GetEntries();
        Assert.Equal(2, entries.Count);
        Assert.Equal("first-pinned", entries[0].Text);
        Assert.True(entries[0].IsPinned);
        Assert.Equal("second-newer", entries[1].Text);
    }

    [Fact]
    public void AddOrPromoteEntry_RespectsMaxCapacityAndPreservesPinnedEntries()
    {
        var svc = new ClipboardHistoryService();
        svc.AddOrPromoteEntry("pinned-keeper");
        var pinned = svc.GetEntries()[0];
        svc.TogglePin(pinned);

        for (var i = 1; i <= ClipboardHistoryService.MaxEntries + 10; i++)
        {
            svc.AddOrPromoteEntry($"item-{i}");
        }

        var entries = svc.GetEntries();
        Assert.Equal(ClipboardHistoryService.MaxEntries, svc.Count);
        Assert.Equal(ClipboardHistoryService.MaxEntries, entries.Count);
        Assert.Contains(entries, e => e.Text == "pinned-keeper" && e.IsPinned);
        Assert.Contains(entries, e => e.Text == $"item-{ClipboardHistoryService.MaxEntries + 10}");
    }

    [Fact]
    public void Clear_KeepPinnedRemovesUnpinnedFirstThenAllOnSecondCall()
    {
        var svc = new ClipboardHistoryService();
        svc.AddOrPromoteEntry("keep-me");
        var pinned = svc.GetEntries()[0];
        svc.TogglePin(pinned);

        svc.AddOrPromoteEntry("drop-1");
        svc.AddOrPromoteEntry("drop-2");

        var removedFirst = svc.Clear(keepPinned: true);
        Assert.Equal(2, removedFirst);
        Assert.Equal(1, svc.Count);
        Assert.Equal("keep-me", svc.GetEntries()[0].Text);

        var removedSecond = svc.Clear(keepPinned: true);
        Assert.Equal(1, removedSecond);
        Assert.Equal(0, svc.Count);
    }

    [Fact]
    public void Clear_KeepPinnedFalseRemovesEverythingImmediately()
    {
        var svc = new ClipboardHistoryService();
        svc.AddOrPromoteEntry("pinned-item");
        svc.TogglePin(svc.GetEntries()[0]);
        svc.AddOrPromoteEntry("regular-item");

        var removed = svc.Clear(keepPinned: false);
        Assert.Equal(2, removed);
        Assert.Equal(0, svc.Count);
    }

    [Fact]
    public void GetEntries_SearchQueryFiltersCaseInsensitively()
    {
        var svc = new ClipboardHistoryService();
        svc.AddOrPromoteEntry("cargo build --release");
        svc.AddOrPromoteEntry("dotnet test -c Release");
        svc.AddOrPromoteEntry("git status");

        var matches = svc.GetEntries("RELEASE");
        Assert.Equal(2, matches.Count);
        Assert.All(matches, e => Assert.Contains("release", e.Text, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AddOrPromoteEntry_NormalizesAndTruncatesLongPreview()
    {
        var svc = new ClipboardHistoryService();
        var longText = "line1\r\nline2\t" + new string('x', 200);
        svc.AddOrPromoteEntry(longText);

        var entry = svc.GetEntries()[0];
        Assert.EndsWith("…", entry.Preview);
        Assert.True(entry.Preview.Length <= 141);
        Assert.DoesNotContain("\r", entry.Preview);
        Assert.DoesNotContain("\n", entry.Preview);
    }
}

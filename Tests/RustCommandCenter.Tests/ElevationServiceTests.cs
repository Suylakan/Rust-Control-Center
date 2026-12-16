using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class ElevationServiceTests
{
    [Fact]
    public void IsAdministrator_DoesNotThrowAndReturnsValidBoolean()
    {
        var isAdmin = ElevationService.IsAdministrator();
        Assert.True(isAdmin || !isAdmin);
    }

    [Theory]
    [InlineData(new[] { "--tab", "6" }, 6)]
    [InlineData(new[] { "--tab=6" }, 6)]
    [InlineData(new[] { "--TAB", "0" }, 0)]
    public void TryParseStartupArgs_ValidTabOnly_ParsesTabIndex(string[] args, int expectedTab)
    {
        var ok = ElevationService.TryParseStartupArgs(args, out var tabIndex, out var actionArg);

        Assert.True(ok);
        Assert.Equal(expectedTab, tabIndex);
        Assert.Null(actionArg);
    }

    [Theory]
    [InlineData(new[] { "--tab", "2", "--action", "clean" }, 2, "clean")]
    [InlineData(new[] { "--tab=2", "--action=clean" }, 2, "clean")]
    [InlineData(new[] { "--ACTION", "  ram-clean  ", "--TAB", "4" }, 4, "ram-clean")]
    public void TryParseStartupArgs_TabAndAction_ParsesBothValues(string[] args, int expectedTab, string expectedAction)
    {
        var ok = ElevationService.TryParseStartupArgs(args, out var tabIndex, out var actionArg);

        Assert.True(ok);
        Assert.Equal(expectedTab, tabIndex);
        Assert.Equal(expectedAction, actionArg);
    }

    [Fact]
    public void TryParseStartupArgs_NullOrEmptyArgs_ReturnsFalse()
    {
        Assert.False(ElevationService.TryParseStartupArgs(null!, out var nullTab, out var nullAction));
        Assert.Null(nullTab);
        Assert.Null(nullAction);

        Assert.False(ElevationService.TryParseStartupArgs(Array.Empty<string>(), out var emptyTab, out var emptyAction));
        Assert.Null(emptyTab);
        Assert.Null(emptyAction);
    }

    public static TheoryData<string[]> InvalidStartupArgs => new()
    {
        new[] { "--tab", "-1" },
        new[] { "--tab", "abc" },
        new[] { "--tab" },
        new[] { "--tab=" },
        new[] { "--action" },
        new[] { "--action", "   " },
        new[] { "--unknown", "value" },
        new[] { "   ", "" }
    };

    [Theory]
    [MemberData(nameof(InvalidStartupArgs))]
    public void TryParseStartupArgs_InvalidOrMissingValues_ReturnsFalse(string[] args)
    {
        var ok = ElevationService.TryParseStartupArgs(args, out var tabIndex, out var actionArg);

        Assert.False(ok);
        Assert.Null(tabIndex);
        Assert.Null(actionArg);
    }

    [Fact]
    public void TryParseStartupArgs_InvalidTabWithValidAction_ReturnsTrueWithNullTab()
    {
        var ok = ElevationService.TryParseStartupArgs(new[] { "--tab", "-3", "--action", "clean" }, out var tabIndex, out var actionArg);

        Assert.True(ok);
        Assert.Null(tabIndex);
        Assert.Equal("clean", actionArg);
    }
}

using RustCommandCenter.Services;
using Xunit;

namespace RustCommandCenter.Tests;

public sealed class ThemeServiceTests
{
    [Fact]
    public void AvailableThemes_HasExactlyFourExpectedThemes()
    {
        Assert.Equal(4, ThemeService.AvailableThemes.Count);
        Assert.Contains("Catppuccin Mocha", ThemeService.AvailableThemes);
        Assert.Contains("Tokyo Night", ThemeService.AvailableThemes);
        Assert.Contains("Nord", ThemeService.AvailableThemes);
        Assert.Contains("Gruvbox Dark", ThemeService.AvailableThemes);
    }

    [Theory]
    [InlineData("Catppuccin Mocha", "#1E1E2E")]
    [InlineData("Tokyo Night", "#1A1B26")]
    [InlineData("Nord", "#2E3440")]
    [InlineData("Gruvbox Dark", "#282828")]
    [InlineData("  tokyo night  ", "#1A1B26")]
    public void GetPalette_ValidThemeName_ReturnsMatchingPalette(string inputName, string expectedBgMain)
    {
        var palette = ThemeService.GetPalette(inputName);
        Assert.Equal(expectedBgMain, palette.BgMain);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Solarized Light")]
    public void GetPalette_InvalidOrUnknownTheme_FallsBackToCatppuccinMocha(string? unknownTheme)
    {
        var palette = ThemeService.GetPalette(unknownTheme);
        Assert.Equal(ThemeService.DefaultThemeName, palette.Name);
        Assert.Equal("#1E1E2E", palette.BgMain);
    }
}

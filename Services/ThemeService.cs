using System.Windows;
using System.Windows.Media;

namespace RustCommandCenter.Services;

public sealed record ThemePalette(
    string Name,
    string BgMain,
    string BgSidebar,
    string BgCrust,
    string BgCard,
    string Surface0,
    string Surface1,
    string Surface2,
    string TextPrimary,
    string TextSubtext,
    string TextMuted,
    string AccentBlue,
    string AccentBlueHover,
    string AccentGreen,
    string AccentRed,
    string AccentPeach,
    string AccentYellow,
    string AccentMauve,
    string AccentTeal);

public static class ThemeService
{
    public const string DefaultThemeName = "Catppuccin Mocha";

    private static readonly ThemePalette CatppuccinMocha = new(
        Name: "Catppuccin Mocha",
        BgMain: "#1E1E2E",
        BgSidebar: "#181825",
        BgCrust: "#11111B",
        BgCard: "#24273A",
        Surface0: "#313244",
        Surface1: "#45475A",
        Surface2: "#585B70",
        TextPrimary: "#CDD6F4",
        TextSubtext: "#A6ADC8",
        TextMuted: "#6C7086",
        AccentBlue: "#89B4FA",
        AccentBlueHover: "#B4BEFE",
        AccentGreen: "#A6E3A1",
        AccentRed: "#F38BA8",
        AccentPeach: "#FAB387",
        AccentYellow: "#F9E2AF",
        AccentMauve: "#CBA6F7",
        AccentTeal: "#94E2D5");

    private static readonly ThemePalette TokyoNight = new(
        Name: "Tokyo Night",
        BgMain: "#1A1B26",
        BgSidebar: "#16161E",
        BgCrust: "#101016",
        BgCard: "#202230",
        Surface0: "#292E42",
        Surface1: "#3B4261",
        Surface2: "#545C7E",
        TextPrimary: "#C0CAF5",
        TextSubtext: "#A9B1D6",
        TextMuted: "#565F89",
        AccentBlue: "#7AA2F7",
        AccentBlueHover: "#89DDFF",
        AccentGreen: "#9ECE6A",
        AccentRed: "#F7768E",
        AccentPeach: "#FF9E64",
        AccentYellow: "#E0AF68",
        AccentMauve: "#BB9AF7",
        AccentTeal: "#73DACA");

    private static readonly ThemePalette Nord = new(
        Name: "Nord",
        BgMain: "#2E3440",
        BgSidebar: "#272C36",
        BgCrust: "#21252E",
        BgCard: "#353C4A",
        Surface0: "#3B4252",
        Surface1: "#434C5E",
        Surface2: "#4C566A",
        TextPrimary: "#ECEFF4",
        TextSubtext: "#D8DEE9",
        TextMuted: "#7B88A1",
        AccentBlue: "#88C0D0",
        AccentBlueHover: "#8FBCBB",
        AccentGreen: "#A3BE8C",
        AccentRed: "#BF616A",
        AccentPeach: "#D08770",
        AccentYellow: "#EBCB8B",
        AccentMauve: "#B48EAD",
        AccentTeal: "#81A1C1");

    private static readonly ThemePalette GruvboxDark = new(
        Name: "Gruvbox Dark",
        BgMain: "#282828",
        BgSidebar: "#1D2021",
        BgCrust: "#161819",
        BgCard: "#32302F",
        Surface0: "#3C3836",
        Surface1: "#504945",
        Surface2: "#665C54",
        TextPrimary: "#EBDBB2",
        TextSubtext: "#D5C4A1",
        TextMuted: "#928374",
        AccentBlue: "#83A598",
        AccentBlueHover: "#A3C4B8",
        AccentGreen: "#B8BB26",
        AccentRed: "#FB4934",
        AccentPeach: "#FE8019",
        AccentYellow: "#FABD2F",
        AccentMauve: "#D3869B",
        AccentTeal: "#8EC07C");

    private static readonly Dictionary<string, ThemePalette> Palettes = new(StringComparer.OrdinalIgnoreCase)
    {
        [CatppuccinMocha.Name] = CatppuccinMocha,
        [TokyoNight.Name] = TokyoNight,
        [Nord.Name] = Nord,
        [GruvboxDark.Name] = GruvboxDark
    };

    public static IReadOnlyList<string> AvailableThemes { get; } = new[]
    {
        CatppuccinMocha.Name,
        TokyoNight.Name,
        Nord.Name,
        GruvboxDark.Name
    };

    public static string CurrentTheme { get; private set; } = DefaultThemeName;

    public static ThemePalette GetPalette(string? themeName)
    {
        if (!string.IsNullOrWhiteSpace(themeName) && Palettes.TryGetValue(themeName.Trim(), out var palette))
            return palette;

        return CatppuccinMocha;
    }

    public static void ApplyTheme(string themeName)
    {
        var palette = GetPalette(themeName);
        CurrentTheme = palette.Name;

        var app = Application.Current;
        if (app is null)
            return;

        if (app.Dispatcher.CheckAccess())
        {
            ApplyPaletteToResources(app.Resources, palette);
        }
        else
        {
            app.Dispatcher.Invoke(() => ApplyPaletteToResources(app.Resources, palette));
        }
    }

    private static void ApplyPaletteToResources(ResourceDictionary resources, ThemePalette palette)
    {
        SetColorAndBrush(resources, "BgMainColor", "BgMainBrush", palette.BgMain);
        SetColorAndBrush(resources, "BgSidebarColor", "BgSidebarBrush", palette.BgSidebar);
        SetColorAndBrush(resources, "BgCrustColor", "BgCrustBrush", palette.BgCrust);
        SetColorAndBrush(resources, "BgCardColor", "BgCardBrush", palette.BgCard);
        SetColorAndBrush(resources, "Surface0Color", "Surface0Brush", palette.Surface0);
        SetColorAndBrush(resources, "Surface1Color", "Surface1Brush", palette.Surface1);
        SetColorAndBrush(resources, "Surface2Color", "Surface2Brush", palette.Surface2);
        SetColorAndBrush(resources, "TextPrimaryColor", "TextPrimaryBrush", palette.TextPrimary);
        SetColorAndBrush(resources, "TextSubtextColor", "TextSubtextBrush", palette.TextSubtext);
        SetColorAndBrush(resources, "TextMutedColor", "TextMutedBrush", palette.TextMuted);
        SetColorAndBrush(resources, "AccentBlueColor", "AccentBlueBrush", palette.AccentBlue);
        SetColorAndBrush(resources, "AccentBlueHoverColor", "AccentBlueHoverBrush", palette.AccentBlueHover);
        SetColorAndBrush(resources, "AccentGreenColor", "AccentGreenBrush", palette.AccentGreen);
        SetColorAndBrush(resources, "AccentRedColor", "AccentRedBrush", palette.AccentRed);
        SetColorAndBrush(resources, "AccentPeachColor", "AccentPeachBrush", palette.AccentPeach);
        SetColorAndBrush(resources, "AccentYellowColor", "AccentYellowBrush", palette.AccentYellow);
        SetColorAndBrush(resources, "AccentMauveColor", "AccentMauveBrush", palette.AccentMauve);
        SetColorAndBrush(resources, "AccentTealColor", "AccentTealBrush", palette.AccentTeal);
    }

    private static void SetColorAndBrush(
        ResourceDictionary resources,
        string colorKey,
        string brushKey,
        string hexColor)
    {
        if (ColorConverter.ConvertFromString(hexColor) is not Color color)
            return;

        resources[colorKey] = color;

        if (resources.Contains(brushKey) && resources[brushKey] is SolidColorBrush existingBrush && !existingBrush.IsFrozen)
        {
            existingBrush.Color = color;
        }
        else
        {
            resources[brushKey] = new SolidColorBrush(color);
        }
    }
}

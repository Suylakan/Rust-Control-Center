using System.Windows;
using RustCommandCenter.Services;

namespace RustCommandCenter;

public partial class App : Application
{
    public static int? StartupTabIndex { get; private set; }
    public static string? StartupActionArg { get; private set; }
    public static bool AllowCloseOnExit { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args is { Length: > 0 })
        {
            AllowCloseOnExit = e.Args.Any(a => string.Equals(a, "--allow-close", StringComparison.OrdinalIgnoreCase));
        }

        if (ElevationService.TryParseStartupArgs(e.Args, out var tabIndex, out var actionArg))
        {
            StartupTabIndex = tabIndex;
            StartupActionArg = actionArg;
        }

        base.OnStartup(e);
    }
}

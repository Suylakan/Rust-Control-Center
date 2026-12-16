namespace RustCommandCenter.Services;

public sealed class AutoTriggerConfig
{
    public bool Enabled { get; set; }

    public List<string> GamingProcesses { get; set; } =
    [
        "VALORANT-Win64-Shipping",
        "RobloxPlayerBeta",
        "cs2",
        "Minecraft",
        "Cyberpunk2077"
    ];

    public List<string> DevProcesses { get; set; } =
    [
        "Zed",
        "Docker Desktop",
        "phpstorm64",
        "devenv"
    ];

    public bool QuietOnBattery { get; set; } = true;
}

public sealed class AutoTriggerService
{
    private static readonly TimeSpan DefaultCooldown = TimeSpan.FromSeconds(120);

    private readonly object _sync = new();
    private readonly Dictionary<WorkMode, DateTimeOffset> _lastTriggeredUtc = new();
    private readonly TimeSpan _cooldown;

    public AutoTriggerService()
        : this(DefaultCooldown)
    {
    }

    public AutoTriggerService(TimeSpan cooldown)
    {
        _cooldown = cooldown < TimeSpan.Zero ? TimeSpan.Zero : cooldown;
    }

    public WorkMode? EvaluateTrigger(
        AutoTriggerConfig config,
        IEnumerable<string> runningProcessNames,
        bool isOnBattery)
    {
        if (config is null || !config.Enabled)
            return null;

        var runningSet = BuildNormalizedSet(runningProcessNames);
        WorkMode? candidate = null;

        if (HasAnyMatch(runningSet, config.GamingProcesses))
        {
            candidate = WorkMode.GamingBoost;
        }
        else if (HasAnyMatch(runningSet, config.DevProcesses))
        {
            candidate = WorkMode.DevWorkspace;
        }
        else if (isOnBattery && config.QuietOnBattery)
        {
            candidate = WorkMode.QuietBattery;
        }

        if (candidate is null)
            return null;

        var now = DateTimeOffset.UtcNow;
        lock (_sync)
        {
            if (_lastTriggeredUtc.TryGetValue(candidate.Value, out var lastTriggered) &&
                now - lastTriggered < _cooldown)
            {
                return null;
            }

            _lastTriggeredUtc[candidate.Value] = now;
            return candidate.Value;
        }
    }

    public TimeSpan GetRemainingCooldown(WorkMode mode)
    {
        lock (_sync)
        {
            if (!_lastTriggeredUtc.TryGetValue(mode, out var lastTriggered))
                return TimeSpan.Zero;

            var remaining = _cooldown - (DateTimeOffset.UtcNow - lastTriggered);
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public void ResetCooldowns()
    {
        lock (_sync)
        {
            _lastTriggeredUtc.Clear();
        }
    }

    private static HashSet<string> BuildNormalizedSet(IEnumerable<string>? processNames)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (processNames is null)
            return set;

        foreach (var raw in processNames)
        {
            var normalized = NormalizeProcessName(raw);
            if (!string.IsNullOrEmpty(normalized))
                set.Add(normalized);
        }

        return set;
    }

    private static bool HasAnyMatch(HashSet<string> runningSet, IEnumerable<string>? configuredNames)
    {
        if (runningSet.Count == 0 || configuredNames is null)
            return false;

        foreach (var raw in configuredNames)
        {
            var normalized = NormalizeProcessName(raw);
            if (!string.IsNullOrEmpty(normalized) && runningSet.Contains(normalized))
                return true;
        }

        return false;
    }

    private static string NormalizeProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var trimmed = name.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^4];

        return trimmed;
    }
}

using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;

namespace RustCommandCenter.Services;

public sealed class ClipboardHistoryEntry
{
    public string Text { get; init; } = string.Empty;
    public string Preview { get; init; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public bool IsPinned { get; set; }

    public string TimestampText => Timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public string PinButtonLabel => IsPinned ? "📌 Sabitli" : "Sabitle";
    public string LengthBadge => $"{Text.Length} kr";
}

public sealed class ClipboardHistoryService
{
    public const int WM_CLIPBOARDUPDATE = 0x031D;
    public const int MaxEntries = 30;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private readonly List<ClipboardHistoryEntry> _entries = new();
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _isListening;
    private string? _lastInternalCopyText;
    private DateTime _lastInternalCopyUtc = DateTime.MinValue;

    public event Action? HistoryChanged;

    public bool IsListening => _isListening;
    public int Count => _entries.Count;

    public bool Attach(IntPtr hwnd, bool seedCurrentClipboard = true)
    {
        if (hwnd == IntPtr.Zero)
            return false;

        if (_isListening && _hwnd == hwnd)
            return true;

        Detach();

        if (AddClipboardFormatListener(hwnd))
        {
            _hwnd = hwnd;
            _isListening = true;

            if (seedCurrentClipboard)
            {
                CaptureCurrentClipboard();
            }

            return true;
        }

        return false;
    }

    public void Detach()
    {
        if (_isListening && _hwnd != IntPtr.Zero)
        {
            try
            {
                _ = RemoveClipboardFormatListener(_hwnd);
            }
            catch
            {
                // Ignore cleanup failure during window shutdown
            }
        }

        _isListening = false;
        _hwnd = IntPtr.Zero;
    }

    public void OnClipboardUpdate()
    {
        CaptureCurrentClipboard();
    }

    public void CaptureCurrentClipboard()
    {
        if (!TryGetClipboardText(out var text) || string.IsNullOrWhiteSpace(text))
            return;

        // Avoid redundant duplicate churn right after our own Copy button click
        if (_lastInternalCopyText is not null &&
            string.Equals(_lastInternalCopyText, text, StringComparison.Ordinal) &&
            (DateTime.UtcNow - _lastInternalCopyUtc).TotalMilliseconds < 600)
        {
            return;
        }

        AddOrPromoteEntry(text);
    }

    public void AddOrPromoteEntry(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        var existingIndex = _entries.FindIndex(e => string.Equals(e.Text, text, StringComparison.Ordinal));
        if (existingIndex >= 0)
        {
            var existing = _entries[existingIndex];
            existing.Timestamp = DateTime.Now;
            _entries.RemoveAt(existingIndex);
            _entries.Insert(0, existing);
        }
        else
        {
            _entries.Insert(0, new ClipboardHistoryEntry
            {
                Text = text,
                Preview = BuildPreview(text),
                Timestamp = DateTime.Now,
                IsPinned = false
            });
        }

        SortAndTrim();
        HistoryChanged?.Invoke();
    }

    public void TogglePin(ClipboardHistoryEntry entry)
    {
        if (entry is null)
            return;

        entry.IsPinned = !entry.IsPinned;
        SortAndTrim();
        HistoryChanged?.Invoke();
    }

    public bool CopyToClipboard(string text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        try
        {
            _lastInternalCopyText = text;
            _lastInternalCopyUtc = DateTime.UtcNow;
            Clipboard.SetDataObject(text, true);
            return true;
        }
        catch
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public int Clear(bool keepPinned = true)
    {
        var before = _entries.Count;
        if (keepPinned)
        {
            var removed = _entries.RemoveAll(e => !e.IsPinned);
            if (removed == 0 && _entries.Count > 0)
            {
                // If everything remaining is pinned and user explicitly clicks Clear again, clear all
                _entries.Clear();
            }
        }
        else
        {
            _entries.Clear();
        }

        var delta = before - _entries.Count;
        if (delta > 0)
        {
            HistoryChanged?.Invoke();
        }
        return delta;
    }

    public IReadOnlyList<ClipboardHistoryEntry> GetEntries(string? searchQuery = null)
    {
        var q = searchQuery?.Trim();
        if (string.IsNullOrEmpty(q))
            return _entries.ToList();

        return _entries
            .Where(e => e.Text.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void SortAndTrim()
    {
        _entries.Sort((a, b) =>
        {
            var pinCompare = b.IsPinned.CompareTo(a.IsPinned);
            return pinCompare != 0 ? pinCompare : b.Timestamp.CompareTo(a.Timestamp);
        });

        while (_entries.Count > MaxEntries)
        {
            var removeIdx = _entries.FindLastIndex(e => !e.IsPinned);
            if (removeIdx < 0)
            {
                removeIdx = _entries.Count - 1;
            }
            _entries.RemoveAt(removeIdx);
        }
    }

    private static bool TryGetClipboardText(out string text)
    {
        text = string.Empty;
        try
        {
            if (!Clipboard.ContainsText())
                return false;

            text = Clipboard.GetText();
            return !string.IsNullOrWhiteSpace(text);
        }
        catch (COMException)
        {
            return false;
        }
        catch (ExternalException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildPreview(string text)
    {
        var singleLine = text
            .Replace("\r\n", " ↵ ", StringComparison.Ordinal)
            .Replace('\n', '↵')
            .Replace('\r', ' ')
            .Replace('\t', ' ')
            .Trim();

        while (singleLine.Contains("  ", StringComparison.Ordinal))
        {
            singleLine = singleLine.Replace("  ", " ", StringComparison.Ordinal);
        }

        const int maxLen = 140;
        return singleLine.Length > maxLen
            ? string.Concat(singleLine.AsSpan(0, maxLen), "…")
            : singleLine;
    }
}

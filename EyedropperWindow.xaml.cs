using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RustCommandCenter;

public partial class EyedropperWindow : Window
{
    private const int LoupeSampleSize = 11;
    private const int LoupeHalf = LoupeSampleSize / 2;

    private readonly System.Drawing.Rectangle _virtualBounds;
    private Bitmap? _screenSnapshot;
    private WriteableBitmap? _loupeBitmap;
    private readonly byte[] _loupePixels = new byte[LoupeSampleSize * LoupeSampleSize * 4];
    private System.Drawing.Color _currentColor = System.Drawing.Color.Empty;

    public System.Drawing.Color? SelectedColor { get; private set; }

    public string? SelectedHex { get; private set; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    public EyedropperWindow()
    {
        InitializeComponent();

        _virtualBounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        CaptureVirtualScreenSnapshot();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        _loupeBitmap = new WriteableBitmap(
            LoupeSampleSize,
            LoupeSampleSize,
            96,
            96,
            PixelFormats.Bgra32,
            null);
        ImgLoupe.Source = _loupeBitmap;

        Loaded += (_, _) =>
        {
            Activate();
            Focus();
            UpdateAtCurrentCursor(null);
        };
    }

    protected override void OnClosed(EventArgs e)
    {
        _screenSnapshot?.Dispose();
        _screenSnapshot = null;
        base.OnClosed(e);
    }

    private void CaptureVirtualScreenSnapshot()
    {
        try
        {
            if (_virtualBounds.Width <= 0 || _virtualBounds.Height <= 0)
                return;

            var bmp = new Bitmap(_virtualBounds.Width, _virtualBounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(
                    _virtualBounds.Left,
                    _virtualBounds.Top,
                    0,
                    0,
                    _virtualBounds.Size,
                    CopyPixelOperation.SourceCopy);
            }

            _screenSnapshot = bmp;
        }
        catch
        {
            _screenSnapshot = null;
        }
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelPick();
        }
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CancelPick();
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        UpdateAtCurrentCursor(e.GetPosition(this));
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        UpdateAtCurrentCursor(e.GetPosition(this));

        if (!_currentColor.IsEmpty)
        {
            SelectedColor = _currentColor;
            SelectedHex = $"#{_currentColor.R:X2}{_currentColor.G:X2}{_currentColor.B:X2}";
            DialogResult = true;
        }
        else
        {
            DialogResult = false;
        }

        Close();
    }

    private void UpdateAtCurrentCursor(System.Windows.Point? dipCursorPos)
    {
        if (!GetCursorPos(out var pt))
            return;

        var screenX = pt.X;
        var screenY = pt.Y;

        var sampled = SampleColorAndLoupe(screenX, screenY);
        _currentColor = sampled;

        var hex = $"#{sampled.R:X2}{sampled.G:X2}{sampled.B:X2}";
        TxtHex.Text = hex;
        TxtRgb.Text = $"{sampled.R}, {sampled.G}, {sampled.B}";
        TxtCoords.Text = $"{screenX}, {screenY} • Esc İptal";
        SwatchPreview.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(sampled.R, sampled.G, sampled.B));

        var canvasPoint = dipCursorPos ?? PointFromScreen(new System.Windows.Point(screenX, screenY));
        PositionLoupeCard(canvasPoint);

        if (LoupeCard.Visibility != Visibility.Visible)
            LoupeCard.Visibility = Visibility.Visible;
    }

    private System.Drawing.Color SampleColorAndLoupe(int screenX, int screenY)
    {
        if (_screenSnapshot is null || _loupeBitmap is null)
            return System.Drawing.Color.Black;

        var centerLocalX = screenX - _virtualBounds.Left;
        var centerLocalY = screenY - _virtualBounds.Top;
        var maxX = _screenSnapshot.Width - 1;
        var maxY = _screenSnapshot.Height - 1;

        var centerColor = System.Drawing.Color.Black;
        int offset = 0;

        for (int dy = -LoupeHalf; dy <= LoupeHalf; dy++)
        {
            var py = Math.Clamp(centerLocalY + dy, 0, maxY);
            for (int dx = -LoupeHalf; dx <= LoupeHalf; dx++)
            {
                var px = Math.Clamp(centerLocalX + dx, 0, maxX);
                var c = _screenSnapshot.GetPixel(px, py);

                if (dx == 0 && dy == 0)
                    centerColor = c;

                _loupePixels[offset++] = c.B;
                _loupePixels[offset++] = c.G;
                _loupePixels[offset++] = c.R;
                _loupePixels[offset++] = 255;
            }
        }

        _loupeBitmap.WritePixels(
            new Int32Rect(0, 0, LoupeSampleSize, LoupeSampleSize),
            _loupePixels,
            LoupeSampleSize * 4,
            0);

        return centerColor;
    }

    private void PositionLoupeCard(System.Windows.Point cursorPos)
    {
        const double cardWidth = 156;
        const double cardHeight = 205;
        const double cursorOffset = 22;

        var targetLeft = cursorPos.X + cursorOffset;
        var targetTop = cursorPos.Y + cursorOffset;

        if (targetLeft + cardWidth > ActualWidth - 8)
            targetLeft = cursorPos.X - cardWidth - cursorOffset;

        if (targetTop + cardHeight > ActualHeight - 8)
            targetTop = cursorPos.Y - cardHeight - cursorOffset;

        Canvas.SetLeft(LoupeCard, Math.Max(6, targetLeft));
        Canvas.SetTop(LoupeCard, Math.Max(6, targetTop));
    }

    private void CancelPick()
    {
        SelectedColor = null;
        SelectedHex = null;
        DialogResult = false;
        Close();
    }
}

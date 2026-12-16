using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace RustCommandCenter;

public partial class RegionSelectorWindow : Window
{
    private bool _isDragging;
    private Point _startPoint;

    public System.Drawing.Rectangle? SelectedRegion { get; private set; }

    public RegionSelectorWindow()
    {
        InitializeComponent();

        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;

        Loaded += (_, _) =>
        {
            PositionHintBadge();
            Activate();
            Focus();
        };
    }

    private void PositionHintBadge()
    {
        HintBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var badgeWidth = HintBadge.DesiredSize.Width;

        // Center hint badge on the primary monitor's top area relative to the virtual screen
        var primaryCenterX = (SystemParameters.PrimaryScreenWidth / 2.0) - SystemParameters.VirtualScreenLeft;
        var primaryTopY = 24.0 - SystemParameters.VirtualScreenTop;

        Canvas.SetLeft(HintBadge, Math.Max(12, primaryCenterX - (badgeWidth / 2.0)));
        Canvas.SetTop(HintBadge, Math.Max(12, primaryTopY));
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelSelection();
        }
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        CancelSelection();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startPoint = e.GetPosition(this);
        _isDragging = true;
        CaptureMouse();

        Canvas.SetLeft(SelectionBorder, _startPoint.X);
        Canvas.SetTop(SelectionBorder, _startPoint.Y);
        SelectionBorder.Width = 0;
        SelectionBorder.Height = 0;
        SelectionBorder.Visibility = Visibility.Visible;
        SizeBadge.Visibility = Visibility.Visible;
        UpdateSelectionVisual(_startPoint);
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDragging)
            return;

        UpdateSelectionVisual(e.GetPosition(this));
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging)
            return;

        _isDragging = false;
        ReleaseMouseCapture();

        var endPoint = e.GetPosition(this);
        var rect = ComputePhysicalRectangle(_startPoint, endPoint);

        if (rect.Width >= 4 && rect.Height >= 4)
        {
            SelectedRegion = rect;
            DialogResult = true;
            Close();
            return;
        }

        // Ignore accidental tiny clicks; allow the user to drag again
        SelectionBorder.Visibility = Visibility.Collapsed;
        SizeBadge.Visibility = Visibility.Collapsed;
    }

    private void UpdateSelectionVisual(Point currentPoint)
    {
        var x = Math.Min(_startPoint.X, currentPoint.X);
        var y = Math.Min(_startPoint.Y, currentPoint.Y);
        var width = Math.Abs(currentPoint.X - _startPoint.X);
        var height = Math.Abs(currentPoint.Y - _startPoint.Y);

        Canvas.SetLeft(SelectionBorder, x);
        Canvas.SetTop(SelectionBorder, y);
        SelectionBorder.Width = width;
        SelectionBorder.Height = height;

        var physicalRect = ComputePhysicalRectangle(_startPoint, currentPoint);
        TxtSelectionSize.Text = $"{physicalRect.Width} × {physicalRect.Height} px";

        var badgeLeft = x;
        var badgeTop = y >= 32 ? y - 28 : y + height + 6;
        Canvas.SetLeft(SizeBadge, Math.Max(4, badgeLeft));
        Canvas.SetTop(SizeBadge, Math.Max(4, badgeTop));
    }

    private System.Drawing.Rectangle ComputePhysicalRectangle(Point p1, Point p2)
    {
        var topLeftDip = new Point(Math.Min(p1.X, p2.X), Math.Min(p1.Y, p2.Y));
        var bottomRightDip = new Point(Math.Max(p1.X, p2.X), Math.Max(p1.Y, p2.Y));

        var topLeftScreen = PointToScreen(topLeftDip);
        var bottomRightScreen = PointToScreen(bottomRightDip);

        var left = (int)Math.Round(topLeftScreen.X);
        var top = (int)Math.Round(topLeftScreen.Y);
        var width = Math.Max(0, (int)Math.Round(bottomRightScreen.X - topLeftScreen.X));
        var height = Math.Max(0, (int)Math.Round(bottomRightScreen.Y - topLeftScreen.Y));

        return new System.Drawing.Rectangle(left, top, width, height);
    }

    private void CancelSelection()
    {
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
        }

        SelectedRegion = null;
        DialogResult = false;
        Close();
    }
}

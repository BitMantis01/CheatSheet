using CheatSheet.App.Platform;
using CheatSheet.Core.Models;
using WpfCanvas = System.Windows.Controls.Canvas;
using WpfMouseButtonEventArgs = System.Windows.Input.MouseButtonEventArgs;
using WpfMouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfPoint = System.Windows.Point;
using WpfSystemParameters = System.Windows.SystemParameters;
using WpfVisibility = System.Windows.Visibility;
using WpfWindow = System.Windows.Window;

namespace CheatSheet.App.UI;

public partial class SelectionOverlayWindow : WpfWindow
{
    private const int MinimumSelectionPixels = 5;
    private const int PostHideFrameFlushDelayMilliseconds = 25;

    private bool _isActive;
    private bool _isDragging;
    private int _selectionGeneration;
    private WpfPoint _visualStartPoint;
    private ScreenPoint _physicalStartPoint = new(0, 0);

    public SelectionOverlayWindow()
    {
        InitializeComponent();
        ApplySettings(new AppSettings());
    }

    public event EventHandler<ScreenRegion>? RegionSelected;
    public event EventHandler? SelectionCancelled;

    public void ApplySettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SelectionBoxStyler.ApplySettings(SelectionBox, settings);
    }

    public void BeginSelection()
    {
        _selectionGeneration++;
        _isActive = true;
        ResetDragState();

        Left = WpfSystemParameters.VirtualScreenLeft;
        Top = WpfSystemParameters.VirtualScreenTop;
        Width = WpfSystemParameters.VirtualScreenWidth;
        Height = WpfSystemParameters.VirtualScreenHeight;

        Show();
        SpanFullVirtualScreen();
        Activate();
    }

    public void HideSelection()
    {
        _selectionGeneration++;
        _isActive = false;
        ResetDragState();

        if (IsVisible)
        {
            Hide();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        SpanFullVirtualScreen();
    }

    private void SpanFullVirtualScreen()
    {
        ScreenBounds virtualBounds = ClickThroughWindowHelper.GetVirtualScreenBounds();
        if (virtualBounds.Width <= 0 || virtualBounds.Height <= 0)
        {
            return;
        }

        ClickThroughWindowHelper.MoveAndResizeWindow(
            this,
            virtualBounds.Left,
            virtualBounds.Top,
            virtualBounds.Width,
            virtualBounds.Height);
    }

    private void OnCanvasMouseLeftButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        if (!_isActive)
        {
            return;
        }

        _isDragging = true;
        _visualStartPoint = e.GetPosition(SelectionCanvas);
        _physicalStartPoint = ClickThroughWindowHelper.GetPhysicalCursorPosition();

        UpdateVisualSelectionBox(_visualStartPoint, _visualStartPoint);
        SelectionBox.Visibility = WpfVisibility.Visible;
        SelectionCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void OnCanvasMouseMove(object sender, WpfMouseEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        WpfPoint currentPoint = e.GetPosition(SelectionCanvas);
        UpdateVisualSelectionBox(_visualStartPoint, currentPoint);
    }

    private void OnCanvasMouseLeftButtonUp(object sender, WpfMouseButtonEventArgs e)
    {
        if (!_isDragging)
        {
            return;
        }

        ScreenPoint physicalEndPoint = ClickThroughWindowHelper.GetPhysicalCursorPosition();
        ScreenRegion region = CreateRegion(_physicalStartPoint, physicalEndPoint);
        e.Handled = true;

        if (region.Width < MinimumSelectionPixels || region.Height < MinimumSelectionPixels)
        {
            CancelFromUserAction();
            return;
        }

        CompleteSelection(region);
    }

    private void OnCanvasMouseRightButtonDown(object sender, WpfMouseButtonEventArgs e)
    {
        e.Handled = true;
        CancelFromUserAction();
    }

    private void UpdateVisualSelectionBox(WpfPoint start, WpfPoint end)
    {
        double left = Math.Min(start.X, end.X);
        double top = Math.Min(start.Y, end.Y);
        double width = Math.Abs(end.X - start.X);
        double height = Math.Abs(end.Y - start.Y);

        WpfCanvas.SetLeft(SelectionBox, left);
        WpfCanvas.SetTop(SelectionBox, top);
        SelectionBox.Width = width;
        SelectionBox.Height = height;
    }

    private void CompleteSelection(ScreenRegion region)
    {
        int completedGeneration = ++_selectionGeneration;
        _isActive = false;
        ResetDragState();
        Hide();

        NotifyRegionSelectedAfterRenderFlush(region, completedGeneration);
    }

    private async void NotifyRegionSelectedAfterRenderFlush(ScreenRegion region, int expectedGeneration)
    {
        // Give DWM a single composition frame after Hide() so the selection border is never captured.
        await Task.Delay(PostHideFrameFlushDelayMilliseconds);

        if (_selectionGeneration == expectedGeneration)
        {
            RegionSelected?.Invoke(this, region);
        }
    }

    private void CancelFromUserAction()
    {
        if (!_isActive)
        {
            return;
        }

        HideSelection();
        SelectionCancelled?.Invoke(this, EventArgs.Empty);
    }

    private void ResetDragState()
    {
        _isDragging = false;

        if (SelectionCanvas.IsMouseCaptured)
        {
            SelectionCanvas.ReleaseMouseCapture();
        }

        SelectionBox.Visibility = WpfVisibility.Collapsed;
        SelectionBox.Width = 0;
        SelectionBox.Height = 0;
    }

    private static ScreenRegion CreateRegion(ScreenPoint start, ScreenPoint end)
    {
        int x = Math.Min(start.X, end.X);
        int y = Math.Min(start.Y, end.Y);
        int width = Math.Abs(end.X - start.X);
        int height = Math.Abs(end.Y - start.Y);
        return new ScreenRegion(x, y, width, height);
    }
}

using CheatSheet.App.Platform;
using CheatSheet.Core.Models;
using CheatSheet.Core.Services;
using WpfBrush = System.Windows.Media.Brush;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfCornerRadius = System.Windows.CornerRadius;
using WpfDropShadowEffect = System.Windows.Media.Effects.DropShadowEffect;
using WpfRenderingBias = System.Windows.Media.Effects.RenderingBias;
using WpfSizeChangedEventArgs = System.Windows.SizeChangedEventArgs;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfThickness = System.Windows.Thickness;
using WpfVisibility = System.Windows.Visibility;
using WpfWindow = System.Windows.Window;

namespace CheatSheet.App.UI;

public partial class AnswerOverlayWindow : WpfWindow, IDisposable
{
    private const double OffscreenCoordinate = -10000;
    private const double HeaderFontScale = 0.77;
    private const double ModelIndicatorFontScale = 0.8;
    private const double ModelIndicatorOpacity = 0.85;
    private const double AnswerFontBonus = 2.0;
    private const double LineHeightMultiplier = 1.45;
    private const double MinHeaderFontSize = 9.0;
    private const string DefaultFooterHint = "Esc to dismiss";

    private static readonly WpfCornerRadius SolidCardCornerRadius = new(10);
    private static readonly WpfCornerRadius ZeroCornerRadius = new(0);
    private static readonly WpfThickness SolidCardBorderThickness = new(1);
    private static readonly WpfThickness ZeroThickness = new(0);
    private static readonly WpfThickness SolidCardPadding = new(14, 11, 14, 11);
    private static readonly WpfThickness TransparentCardPadding = new(6, 4, 6, 4);

    private static readonly WpfDropShadowEffect DarkTextShadowEffect = CreateFrozenDropShadow(
        r: 0x00, g: 0x00, b: 0x00,
        shadowDepth: 1.0,
        direction: 315,
        blurRadius: 4.5,
        opacity: 0.92);

    private static readonly WpfDropShadowEffect LightTextHaloEffect = CreateFrozenDropShadow(
        r: 0xFF, g: 0xFF, b: 0xFF,
        shadowDepth: 0.0,
        direction: 0,
        blurRadius: 5.0,
        opacity: 0.95);

    private static readonly OverlayPalette DarkPalette = new(
        CardBackground: CreateFrozenBrush(0x14, 0x18, 0x20),
        CardBorder: CreateFrozenBrush(0x2A, 0x34, 0x44),
        PrimaryText: CreateFrozenBrush(0xF8, 0xFA, 0xFC),
        SecondaryText: CreateFrozenBrush(0xCB, 0xD5, 0xE1),
        MutedText: CreateFrozenBrush(0x64, 0x74, 0x8B),
        Accent: CreateFrozenBrush(0x38, 0xBD, 0xF8),
        SubtleHeader: CreateFrozenBrush(0x94, 0xA3, 0xB8),
        Divider: CreateFrozenBrush(0x23, 0x2C, 0x3B),
        ErrorAccent: CreateFrozenBrush(0xF8, 0x71, 0x71),
        WarningAccent: CreateFrozenBrush(0xFB, 0xBF, 0x24));

    private static readonly OverlayPalette LightPalette = new(
        CardBackground: CreateFrozenBrush(0xF8, 0xFA, 0xFC),
        CardBorder: CreateFrozenBrush(0xCB, 0xD5, 0xE1),
        PrimaryText: CreateFrozenBrush(0x0F, 0x17, 0x2A),
        SecondaryText: CreateFrozenBrush(0x33, 0x41, 0x55),
        MutedText: CreateFrozenBrush(0x64, 0x74, 0x8B),
        Accent: CreateFrozenBrush(0x02, 0x84, 0xC7),
        SubtleHeader: CreateFrozenBrush(0x47, 0x55, 0x69),
        Divider: CreateFrozenBrush(0xE2, 0xE8, 0xF0),
        ErrorAccent: CreateFrozenBrush(0xDC, 0x26, 0x26),
        WarningAccent: CreateFrozenBrush(0xD9, 0x77, 0x06));

    private readonly CursorTracker _cursorTracker;
    private AppSettings _currentSettings = new();
    private SolverResult? _activeResult;
    private bool _isDisposed;

    public AnswerOverlayWindow()
    {
        InitializeComponent();
        _cursorTracker = new CursorTracker(Dispatcher);
        _cursorTracker.CursorMoved += OnCursorMoved;
        SizeChanged += OnOverlaySizeChanged;
    }

    public void ShowThinking(AppSettings settings, string activeModelLabel = "")
    {
        if (_isDisposed)
        {
            return;
        }

        _activeResult = null;
        ApplyVisualSettings(settings);
        ApplyThinkingModelLabel(activeModelLabel);

        ThinkingPanel.Visibility = WpfVisibility.Visible;
        AnswerPanel.Visibility = WpfVisibility.Collapsed;
        ErrorPanel.Visibility = WpfVisibility.Collapsed;

        PresentAtCursor();
    }

    public void UpdateThinkingModel(string activeModelLabel)
    {
        if (_isDisposed || ThinkingPanel.Visibility != WpfVisibility.Visible)
        {
            return;
        }

        ApplyThinkingModelLabel(activeModelLabel);

        if (IsVisible)
        {
            UpdateLayout();
            PositionAtCurrentCursor();
        }
    }

    public void ShowResult(SolverResult result, AppSettings settings)
    {
        if (_isDisposed)
        {
            return;
        }

        _activeResult = result;
        ApplyVisualSettings(settings);

        ThinkingPanel.Visibility = WpfVisibility.Collapsed;

        if (result.IsSuccess)
        {
            PopulateSuccessContent(result, settings);
        }
        else
        {
            PopulateErrorContent(result);
        }

        PresentAtCursor();
    }

    public void ApplySettings(AppSettings settings)
    {
        if (_isDisposed)
        {
            return;
        }

        ApplyVisualSettings(settings);

        if (_activeResult is { IsSuccess: true })
        {
            UpdateExplanationVisibility(_activeResult.Explanation, settings.ShowExplanation);
        }

        if (_activeResult is { IsSuccess: false })
        {
            ApplyErrorAccentColors(_activeResult.ErrorKind);
        }

        if (IsVisible)
        {
            UpdateLayout();
            PositionAtCurrentCursor();
        }
    }

    public void HideOverlay()
    {
        if (_isDisposed)
        {
            return;
        }

        _cursorTracker.Stop();
        _activeResult = null;

        if (IsVisible)
        {
            Hide();
        }
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        SizeChanged -= OnOverlaySizeChanged;
        _cursorTracker.CursorMoved -= OnCursorMoved;
        _cursorTracker.Dispose();
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ClickThroughWindowHelper.ApplyClickThroughStyles(this);
    }

    private void PopulateSuccessContent(SolverResult result, AppSettings settings)
    {
        ErrorPanel.Visibility = WpfVisibility.Collapsed;
        AnswerPanel.Visibility = WpfVisibility.Visible;

        FinalAnswerText.Text = string.IsNullOrWhiteSpace(result.FinalAnswer)
            ? "(No final answer returned)"
            : result.FinalAnswer.Trim();

        ExplanationText.Text = result.Explanation.Trim();
        UpdateExplanationVisibility(result.Explanation, settings.ShowExplanation);
        AnswerFooterHint.Text = FormatFooterHint(result.ModelUsed);
    }

    private void PopulateErrorContent(SolverResult result)
    {
        AnswerPanel.Visibility = WpfVisibility.Collapsed;
        ErrorPanel.Visibility = WpfVisibility.Visible;

        ErrorTitleText.Text = FormatErrorTitle(result.ErrorKind);
        ErrorMessageText.Text = string.IsNullOrWhiteSpace(result.ErrorMessage)
            ? "An unexpected error occurred."
            : result.ErrorMessage.Trim();
        ErrorFooterHint.Text = FormatFooterHint(result.ModelUsed);

        ApplyErrorAccentColors(result.ErrorKind);
    }

    private void ApplyVisualSettings(AppSettings settings)
    {
        _currentSettings = settings;
        OverlayPalette palette = GetPalette(settings.Theme);

        double clampedOpacity = Math.Clamp(settings.Opacity, AppSettings.MinOpacity, AppSettings.MaxOpacity);
        int clampedWidth = Math.Clamp(settings.MaxWidth, AppSettings.MinOverlayWidth, AppSettings.MaxOverlayWidth);
        double clampedFontSize = Math.Clamp(settings.FontSize, AppSettings.MinFontSize, AppSettings.MaxFontSize);
        double headerSize = Math.Max(MinHeaderFontSize, Math.Round(clampedFontSize * HeaderFontScale, 1));
        double modelIndicatorSize = Math.Max(MinHeaderFontSize, Math.Round(clampedFontSize * ModelIndicatorFontScale, 1));
        WpfBrush subtleIndicatorBrush = settings.TransparentBackground ? palette.SubtleHeader : palette.MutedText;

        Opacity = clampedOpacity;
        CardBorder.MaxWidth = clampedWidth;

        if (settings.TransparentBackground)
        {
            ApplyTransparentBackgroundStyle(settings.Theme);
        }
        else
        {
            ApplySolidCardStyle(settings.Theme);
        }

        ThinkingDot.Fill = palette.Accent;
        ThinkingText.Foreground = palette.PrimaryText;
        ThinkingText.FontSize = clampedFontSize;
        ThinkingModelText.Foreground = subtleIndicatorBrush;
        ThinkingModelText.FontSize = modelIndicatorSize;
        ThinkingModelText.Opacity = ModelIndicatorOpacity;

        FinalAnswerHeader.Foreground = palette.Accent;
        FinalAnswerHeader.FontSize = headerSize;
        FinalAnswerText.Foreground = palette.PrimaryText;
        FinalAnswerText.FontSize = clampedFontSize + AnswerFontBonus;

        SectionDivider.Background = palette.Divider;
        ExplanationHeader.Foreground = palette.SubtleHeader;
        ExplanationHeader.FontSize = headerSize;
        ExplanationText.Foreground = palette.SecondaryText;
        ExplanationText.FontSize = clampedFontSize;
        ExplanationText.LineHeight = Math.Round(clampedFontSize * LineHeightMultiplier, 1);

        ErrorMessageText.Foreground = palette.SecondaryText;
        ErrorMessageText.FontSize = clampedFontSize;
        ErrorTitleText.FontSize = clampedFontSize;

        AnswerFooterHint.Foreground = subtleIndicatorBrush;
        AnswerFooterHint.FontSize = modelIndicatorSize;
        AnswerFooterHint.Opacity = ModelIndicatorOpacity;
        ErrorFooterHint.Foreground = subtleIndicatorBrush;
        ErrorFooterHint.FontSize = modelIndicatorSize;
        ErrorFooterHint.Opacity = ModelIndicatorOpacity;
    }

    private void ApplySolidCardStyle(OverlayTheme theme)
    {
        OverlayPalette palette = GetPalette(theme);

        CardBorder.Background = palette.CardBackground;
        CardBorder.BorderBrush = palette.CardBorder;
        CardBorder.BorderThickness = SolidCardBorderThickness;
        CardBorder.CornerRadius = SolidCardCornerRadius;
        CardBorder.Padding = SolidCardPadding;
        CardBorder.Effect = null;

        ContentGrid.Effect = null;
    }

    private void ApplyTransparentBackgroundStyle(OverlayTheme theme)
    {
        CardBorder.Background = WpfBrushes.Transparent;
        CardBorder.BorderBrush = WpfBrushes.Transparent;
        CardBorder.BorderThickness = ZeroThickness;
        CardBorder.CornerRadius = ZeroCornerRadius;
        CardBorder.Padding = TransparentCardPadding;
        CardBorder.Effect = null;

        ContentGrid.Effect = theme == OverlayTheme.Light
            ? LightTextHaloEffect
            : DarkTextShadowEffect;
    }

    private void ApplyErrorAccentColors(SolverErrorKind errorKind)
    {
        OverlayPalette palette = GetPalette(_currentSettings.Theme);
        WpfBrush accent = IsWarningError(errorKind) ? palette.WarningAccent : palette.ErrorAccent;

        ErrorAccentBar.Background = accent;
        ErrorTitleText.Foreground = accent;

        if (!_currentSettings.TransparentBackground)
        {
            CardBorder.BorderBrush = accent;
        }
    }

    private static OverlayPalette GetPalette(OverlayTheme theme) =>
        theme == OverlayTheme.Light ? LightPalette : DarkPalette;

    private void ApplyThinkingModelLabel(string? activeModelLabel)
    {
        if (string.IsNullOrWhiteSpace(activeModelLabel))
        {
            ThinkingModelText.Text = string.Empty;
            ThinkingModelText.Visibility = WpfVisibility.Collapsed;
            return;
        }

        ThinkingModelText.Text = activeModelLabel.Trim();
        ThinkingModelText.Visibility = WpfVisibility.Visible;
    }

    private static string FormatFooterHint(string? modelUsed) =>
        string.IsNullOrWhiteSpace(modelUsed)
            ? DefaultFooterHint
            : $"{modelUsed.Trim()} · {DefaultFooterHint}";

    private void UpdateExplanationVisibility(string explanation, bool showExplanation)
    {
        bool hasExplanation = showExplanation && !string.IsNullOrWhiteSpace(explanation);
        ExplanationSection.Visibility = hasExplanation ? WpfVisibility.Visible : WpfVisibility.Collapsed;
    }

    private void PresentAtCursor()
    {
        if (!IsVisible)
        {
            Left = OffscreenCoordinate;
            Top = OffscreenCoordinate;
            Show();
        }

        UpdateLayout();
        PositionAtCurrentCursor();
        _cursorTracker.Start();
    }

    private void PositionAtCurrentCursor()
    {
        ScreenPoint cursor = ClickThroughWindowHelper.GetPhysicalCursorPosition();
        ScreenBounds monitorWorkArea = ClickThroughWindowHelper.GetMonitorWorkAreaForPoint(cursor);
        MoveRelativeToCursor(cursor, monitorWorkArea);
    }

    private void MoveRelativeToCursor(ScreenPoint cursor, ScreenBounds monitorWorkArea)
    {
        OverlaySize physicalSize = ClickThroughWindowHelper.GetWindowPhysicalSize(this);
        ScreenPoint targetPosition = OverlayPositionCalculator.CalculatePosition(
            cursor,
            physicalSize,
            monitorWorkArea,
            _currentSettings.CursorOffsetX,
            _currentSettings.CursorOffsetY);

        ClickThroughWindowHelper.MoveWindowNoActivate(this, targetPosition.X, targetPosition.Y);
    }

    private void OnCursorMoved(object? sender, CursorMovedEventArgs e)
    {
        if (!IsVisible || _isDisposed)
        {
            return;
        }

        MoveRelativeToCursor(e.CursorPosition, e.MonitorWorkArea);
    }

    private void OnOverlaySizeChanged(object sender, WpfSizeChangedEventArgs e)
    {
        if (!IsVisible || _isDisposed)
        {
            return;
        }

        PositionAtCurrentCursor();
    }

    private static bool IsWarningError(SolverErrorKind errorKind) =>
        errorKind is SolverErrorKind.MissingApiKey
            or SolverErrorKind.RateLimited
            or SolverErrorKind.ServiceUnavailable
            or SolverErrorKind.Timeout;

    private static string FormatErrorTitle(SolverErrorKind errorKind) => errorKind switch
    {
        SolverErrorKind.MissingApiKey => "API Key Required",
        SolverErrorKind.AuthenticationFailed => "Authentication Failed",
        SolverErrorKind.RateLimited => "Rate Limit Reached",
        SolverErrorKind.ServiceUnavailable => "Service Unavailable",
        SolverErrorKind.NetworkError => "Network Error",
        SolverErrorKind.Timeout => "Request Timed Out",
        SolverErrorKind.InvalidResponse => "Unexpected Response",
        SolverErrorKind.Cancelled => "Cancelled",
        _ => "Unable to Solve"
    };

    private static WpfSolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new WpfSolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static WpfDropShadowEffect CreateFrozenDropShadow(
        byte r,
        byte g,
        byte b,
        double shadowDepth,
        double direction,
        double blurRadius,
        double opacity)
    {
        var effect = new WpfDropShadowEffect
        {
            Color = WpfColor.FromRgb(r, g, b),
            ShadowDepth = shadowDepth,
            Direction = direction,
            BlurRadius = blurRadius,
            Opacity = opacity,
            RenderingBias = WpfRenderingBias.Quality
        };
        effect.Freeze();
        return effect;
    }

    private sealed record OverlayPalette(
        WpfBrush CardBackground,
        WpfBrush CardBorder,
        WpfBrush PrimaryText,
        WpfBrush SecondaryText,
        WpfBrush MutedText,
        WpfBrush Accent,
        WpfBrush SubtleHeader,
        WpfBrush Divider,
        WpfBrush ErrorAccent,
        WpfBrush WarningAccent);
}

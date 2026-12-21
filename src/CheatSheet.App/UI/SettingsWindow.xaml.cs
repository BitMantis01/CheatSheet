using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using WpfColor = System.Windows.Media.Color;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfMessageBox = System.Windows.MessageBox;
using WpfMessageBoxButton = System.Windows.MessageBoxButton;
using WpfMessageBoxImage = System.Windows.MessageBoxImage;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfRoutedPropertyChangedDoubleEventArgs = System.Windows.RoutedPropertyChangedEventArgs<double>;
using WpfSelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfTextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using WpfVisibility = System.Windows.Visibility;
using WpfWindow = System.Windows.Window;

namespace CheatSheet.App.UI;

public partial class SettingsWindow : WpfWindow
{
    private static SolverResult CreatePreviewSampleResult(AppSettings previewSettings) =>
        SolverResult.Success(
            finalAnswer: "39",
            explanation: "7 × 5 = 35, then 4 + 35 = 39.",
            modelUsed: previewSettings.ResolvePrimaryModelName());

    private static readonly IReadOnlyList<AiProvider> PrimaryProviderChoices =
    [
        AiProvider.Gemini,
        AiProvider.DeepSeek
    ];

    private static readonly IReadOnlyList<AiProvider> FallbackProviderChoices =
    [
        AiProvider.DeepSeek,
        AiProvider.Gemini
    ];

    private static readonly IReadOnlyList<SelectionColorPreset> SelectionColorPresets =
    [
        new("Black (#000000)", "#000000"),
        new("Dark Gray (#333333)", "#333333"),
        new("Gray (#666666)", "#666666"),
        new("White (#FFFFFF)", "#FFFFFF"),
        new("Cyan (#38BDF8)", "#38BDF8")
    ];

    private readonly AppSettings _initialSettings;
    private readonly ISecretProtector _secretProtector;
    private readonly IOverlayPresenter _overlayPresenter;
    private readonly IStartupRegistrationService _startupRegistrationService;
    private readonly Action<AppSettings> _onSettingsSaved;
    private readonly Action? _openUpdatesAction;
    private readonly string _currentVersion;
    private readonly IAppLogger? _logger;

    // Must start true so XAML ValueChanged/SelectionChanged events fired during InitializeComponent()
    // do not access UI element fields before they are constructed.
    private bool _isInitializing = true;
    private bool _isPreviewActive;
    private bool _wasSaved;

    public SettingsWindow(
        AppSettings currentSettings,
        ISecretProtector secretProtector,
        IOverlayPresenter overlayPresenter,
        IStartupRegistrationService startupRegistrationService,
        Action<AppSettings> onSettingsSaved,
        IAppLogger? logger = null,
        string currentVersion = "1.0.0",
        Action? openUpdatesAction = null)
    {
        _initialSettings = currentSettings ?? throw new ArgumentNullException(nameof(currentSettings));
        _secretProtector = secretProtector ?? throw new ArgumentNullException(nameof(secretProtector));
        _overlayPresenter = overlayPresenter ?? throw new ArgumentNullException(nameof(overlayPresenter));
        _startupRegistrationService = startupRegistrationService
            ?? throw new ArgumentNullException(nameof(startupRegistrationService));
        _onSettingsSaved = onSettingsSaved ?? throw new ArgumentNullException(nameof(onSettingsSaved));
        _logger = logger;
        _currentVersion = string.IsNullOrWhiteSpace(currentVersion) ? "1.0.0" : currentVersion.Trim();
        _openUpdatesAction = openUpdatesAction;

        InitializeComponent();
        PopulateStaticChoices();
        LoadSettingsIntoControls(_initialSettings);
    }

    protected override void OnClosed(EventArgs e)
    {
        StopLivePreview();

        if (!_wasSaved)
        {
            _overlayPresenter.ApplySettings(_initialSettings);
        }

        base.OnClosed(e);
    }

    private void PopulateStaticChoices()
    {
        ThemeComboBox.ItemsSource = Enum.GetValues<OverlayTheme>();
        SelectionOutlineStyleComboBox.ItemsSource = Enum.GetValues<SelectionOutlineStyle>();
        SelectionColorComboBox.ItemsSource = SelectionColorPresets;
        PrimaryProviderComboBox.ItemsSource = PrimaryProviderChoices;
        FallbackProviderComboBox.ItemsSource = FallbackProviderChoices;
        ThinkingLevelComboBox.ItemsSource = Enum.GetValues<ThinkingLevel>();
        CaptureKeyComboBox.ItemsSource = HotkeyKeyCatalog.SupportedKeys;
        DismissKeyComboBox.ItemsSource = HotkeyKeyCatalog.SupportedKeys;
    }

    private void LoadSettingsIntoControls(AppSettings settings)
    {
        _isInitializing = true;

        OpacitySlider.Value = Math.Clamp(settings.Opacity, AppSettings.MinOpacity, AppSettings.MaxOpacity);
        MaxWidthSlider.Value = Math.Clamp(settings.MaxWidth, AppSettings.MinOverlayWidth, AppSettings.MaxOverlayWidth);
        FontSizeSlider.Value = Math.Clamp(settings.FontSize, AppSettings.MinFontSize, AppSettings.MaxFontSize);
        OffsetXSlider.Value = Math.Clamp(settings.CursorOffsetX, 0, 64);
        OffsetYSlider.Value = Math.Clamp(settings.CursorOffsetY, 0, 64);

        ThemeComboBox.SelectedItem = settings.Theme;
        ShowExplanationCheckBox.IsChecked = settings.ShowExplanation;
        TransparentBackgroundCheckBox.IsChecked = settings.TransparentBackground;

        SelectionOutlineStyleComboBox.SelectedItem = Enum.IsDefined(settings.SelectionOutlineStyle)
            ? settings.SelectionOutlineStyle
            : SelectionOutlineStyle.Dashed;
        string outlineColor = SelectionBoxStyler.TryParseHexColor(settings.SelectionOutlineColor, out _)
            ? settings.SelectionOutlineColor.Trim()
            : AppSettings.DefaultSelectionOutlineColor;
        SelectionColorComboBox.Text = outlineColor;
        SelectionThicknessSlider.Value = Math.Clamp(
            settings.SelectionOutlineThickness,
            AppSettings.MinSelectionThickness,
            AppSettings.MaxSelectionThickness);
        SelectionOpacitySlider.Value = Math.Clamp(
            settings.SelectionOutlineOpacity,
            AppSettings.MinSelectionOpacity,
            AppSettings.MaxSelectionOpacity);
        SelectionFillCheckBox.IsChecked = settings.SelectionFillEnabled;

        AiProvider primaryProvider = Enum.IsDefined(settings.PrimaryProvider)
            ? settings.PrimaryProvider
            : AiProvider.Gemini;
        PrimaryProviderComboBox.SelectedItem = primaryProvider;
        PopulateModelPresets(PrimaryModelComboBox, primaryProvider, settings.ResolvePrimaryModelName());

        ThinkingLevelComboBox.SelectedItem = settings.ThinkingLevel;

        EnableFallbackCheckBox.IsChecked = settings.EnableFallback;
        AiProvider fallbackProvider = Enum.IsDefined(settings.FallbackProvider)
            ? settings.FallbackProvider
            : AiProvider.DeepSeek;
        FallbackProviderComboBox.SelectedItem = fallbackProvider;
        PopulateModelPresets(FallbackModelComboBox, fallbackProvider, settings.ResolveFallbackModelName());
        UpdateFallbackControlsEnabledState();

        ApiKeyPasswordBox.Password = _secretProtector.Unprotect(settings.EncryptedApiKey);
        DeepSeekApiKeyPasswordBox.Password = _secretProtector.Unprotect(settings.EncryptedDeepSeekApiKey);

        LoadCaptureHotkey(settings.CaptureHotkey);
        LoadDismissHotkey(settings.DismissHotkey);
        AutoStartCheckBox.IsChecked = ReadAutoStartStateSafely();
        UpdateRepositoryTextBox.Text = string.IsNullOrWhiteSpace(settings.UpdateRepository)
            ? AppSettings.DefaultUpdateRepository
            : settings.UpdateRepository.Trim();
        GitHubTokenPasswordBox.Password = _secretProtector.Unprotect(settings.EncryptedGitHubToken);
        InstalledVersionText.Text = $"Installed version: {FormatVersionTag(_currentVersion)}";
        SettingsCheckUpdatesButton.IsEnabled = _openUpdatesAction is not null;
        RefreshSliderLabels();
        RefreshSelectionPreview(outlineColor);

        _isInitializing = false;
    }

    private bool ReadAutoStartStateSafely()
    {
        try
        {
            return _startupRegistrationService.IsAutoStartEnabled();
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("Startup", $"Could not read Windows startup registration: {ex.Message}");
            return false;
        }
    }

    private void LoadCaptureHotkey(HotkeyBinding binding)
    {
        CaptureCtrlCheckBox.IsChecked = binding.Modifiers.HasFlag(KeyModifiers.Control);
        CaptureAltCheckBox.IsChecked = binding.Modifiers.HasFlag(KeyModifiers.Alt);
        CaptureShiftCheckBox.IsChecked = binding.Modifiers.HasFlag(KeyModifiers.Shift);
        CaptureKeyComboBox.SelectedItem = HotkeyKeyCatalog.FindOrDefault(binding.VirtualKey);
    }

    private void LoadDismissHotkey(HotkeyBinding binding)
    {
        DismissCtrlCheckBox.IsChecked = binding.Modifiers.HasFlag(KeyModifiers.Control);
        DismissAltCheckBox.IsChecked = binding.Modifiers.HasFlag(KeyModifiers.Alt);
        DismissShiftCheckBox.IsChecked = binding.Modifiers.HasFlag(KeyModifiers.Shift);
        DismissKeyComboBox.SelectedItem = HotkeyKeyCatalog.FindOrDefault(binding.VirtualKey);
    }

    private void OnPrimaryProviderChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        AiProvider selectedProvider = ReadSelectedPrimaryProvider();
        PopulateModelPresets(PrimaryModelComboBox, selectedProvider, AppSettings.GetDefaultModel(selectedProvider));
        RefreshLivePreviewSampleIfActive();
    }

    private void OnPrimaryModelChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshLivePreviewSampleIfActive();
    }

    private void OnPrimaryModelTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshLivePreviewSampleIfActive();
    }

    private void OnEnableFallbackChanged(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateFallbackControlsEnabledState();
    }

    private void OnFallbackProviderChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        AiProvider selectedProvider = ReadSelectedFallbackProvider();
        PopulateModelPresets(FallbackModelComboBox, selectedProvider, AppSettings.GetDefaultModel(selectedProvider));
    }

    private void UpdateFallbackControlsEnabledState()
    {
        bool enabled = EnableFallbackCheckBox.IsChecked == true;
        FallbackProviderComboBox.IsEnabled = enabled;
        FallbackModelComboBox.IsEnabled = enabled;
    }

    private static void PopulateModelPresets(WpfComboBox comboBox, AiProvider provider, string modelText)
    {
        comboBox.ItemsSource = AppSettings.GetPresetModels(provider);
        comboBox.Text = string.IsNullOrWhiteSpace(modelText)
            ? AppSettings.GetDefaultModel(provider)
            : modelText.Trim();
    }

    private void OnAppearanceSettingChanged(object sender, WpfRoutedPropertyChangedDoubleEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSliderLabels();
        UpdateLivePreviewIfActive();
    }

    private void OnAppearanceComboChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateLivePreviewIfActive();
    }

    private void OnAppearanceCheckChanged(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateLivePreviewIfActive();
    }

    private void OnSelectionStyleComboChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSelectionPreview();
        UpdateLivePreviewIfActive();
    }

    private void OnSelectionColorComboChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (SelectionColorComboBox.SelectedItem is SelectionColorPreset preset)
        {
            RefreshSelectionPreview(preset.Hex);
            UpdateLivePreviewIfActive(preset.Hex);
        }
    }

    private void OnSelectionColorTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSelectionPreview();
        UpdateLivePreviewIfActive();
    }

    private void OnSelectionSliderChanged(object sender, WpfRoutedPropertyChangedDoubleEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSliderLabels();
        RefreshSelectionPreview();
        UpdateLivePreviewIfActive();
    }

    private void OnSelectionCheckChanged(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSelectionPreview();
        UpdateLivePreviewIfActive();
    }

    private void OnLivePreviewChecked(object sender, WpfRoutedEventArgs e) =>
        StartLivePreview();

    private void OnLivePreviewUnchecked(object sender, WpfRoutedEventArgs e) =>
        StopLivePreview();

    private void OnSaveClicked(object sender, WpfRoutedEventArgs e)
    {
        HotkeyBinding captureHotkey = ReadCaptureHotkey();
        HotkeyBinding dismissHotkey = ReadDismissHotkey();
        AiProvider primaryProvider = ReadSelectedPrimaryProvider();
        string primaryModelName = (PrimaryModelComboBox.Text ?? string.Empty).Trim();
        bool enableFallback = EnableFallbackCheckBox.IsChecked == true;
        AiProvider fallbackProvider = ReadSelectedFallbackProvider();
        string rawFallbackModelName = (FallbackModelComboBox.Text ?? string.Empty).Trim();
        string selectionOutlineColor = (SelectionColorComboBox.Text ?? string.Empty).Trim();
        string rawUpdateRepository = (UpdateRepositoryTextBox.Text ?? string.Empty).Trim();

        string? validationError = ValidateInputs(
            primaryProvider,
            primaryModelName,
            enableFallback,
            fallbackProvider,
            rawFallbackModelName,
            selectionOutlineColor,
            captureHotkey,
            dismissHotkey,
            rawUpdateRepository);
        if (validationError is not null)
        {
            ShowValidationError(validationError);
            return;
        }

        HideValidationError();
        string fallbackModelName = string.IsNullOrWhiteSpace(rawFallbackModelName)
            ? AppSettings.GetDefaultModel(fallbackProvider)
            : rawFallbackModelName;
        string updateRepository = string.IsNullOrWhiteSpace(rawUpdateRepository)
            ? AppSettings.DefaultUpdateRepository
            : rawUpdateRepository;

        AppSettings updatedSettings = BuildUpdatedSettings(
            primaryProvider,
            primaryModelName,
            enableFallback,
            fallbackProvider,
            fallbackModelName,
            selectionOutlineColor,
            captureHotkey,
            dismissHotkey,
            updateRepository);

        StopLivePreview();
        _wasSaved = true;
        _onSettingsSaved(updatedSettings);
        ApplyAutoStartSettingSafely(AutoStartCheckBox.IsChecked == true);
        Close();
    }

    private void ApplyAutoStartSettingSafely(bool enableAutoStart)
    {
        try
        {
            if (enableAutoStart)
            {
                _startupRegistrationService.EnableAutoStart();
            }
            else
            {
                _startupRegistrationService.DisableAutoStart();
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError("Startup", $"Failed to update Windows auto-startup setting: {ex.Message}");
            WpfMessageBox.Show(
                this,
                $"Your settings were saved, but CheatSheet could not update the Windows auto-startup setting:\n\n{ex.Message}",
                "Startup Setting Warning",
                WpfMessageBoxButton.OK,
                WpfMessageBoxImage.Warning);
        }
    }

    private void OnCancelClicked(object sender, WpfRoutedEventArgs e) =>
        Close();

    private void OnCheckForUpdatesClicked(object sender, WpfRoutedEventArgs e) =>
        _openUpdatesAction?.Invoke();

    private void StartLivePreview()
    {
        _isPreviewActive = true;
        LivePreviewToggle.Content = "Stop Preview";
        AppSettings previewSettings = BuildAppearancePreviewSettings();
        _overlayPresenter.ShowResult(CreatePreviewSampleResult(previewSettings), previewSettings);
    }

    private void StopLivePreview()
    {
        if (!_isPreviewActive)
        {
            return;
        }

        _isPreviewActive = false;
        LivePreviewToggle.Content = "Live Preview";
        _overlayPresenter.HideAnswerOverlay();
    }

    private void UpdateLivePreviewIfActive(string? overrideSelectionColor = null)
    {
        if (!_isPreviewActive)
        {
            return;
        }

        _overlayPresenter.ApplySettings(BuildAppearancePreviewSettings(overrideSelectionColor));
    }

    private void RefreshLivePreviewSampleIfActive()
    {
        if (!_isPreviewActive)
        {
            return;
        }

        AppSettings previewSettings = BuildAppearancePreviewSettings();
        _overlayPresenter.ShowResult(CreatePreviewSampleResult(previewSettings), previewSettings);
    }

    private void RefreshSliderLabels()
    {
        OpacityValueLabel.Text = $"{Math.Round(OpacitySlider.Value * 100):0}%";
        MaxWidthValueLabel.Text = $"{Math.Round(MaxWidthSlider.Value):0} px";
        FontSizeValueLabel.Text = $"{FontSizeSlider.Value:0.#} pt";
        OffsetXValueLabel.Text = $"{Math.Round(OffsetXSlider.Value):0} px";
        OffsetYValueLabel.Text = $"{Math.Round(OffsetYSlider.Value):0} px";
        SelectionThicknessValueLabel.Text = $"{SelectionThicknessSlider.Value:0.0#} px";
        SelectionOpacityValueLabel.Text = $"{Math.Round(SelectionOpacitySlider.Value * 100):0}%";
    }

    private void RefreshSelectionPreview(string? overrideSelectionColor = null)
    {
        AppSettings previewSettings = BuildAppearancePreviewSettings(overrideSelectionColor);
        WpfColor swatchColor = SelectionBoxStyler.ParseOutlineColorOrDefault(previewSettings.SelectionOutlineColor);
        var swatchBrush = new WpfSolidColorBrush(swatchColor);
        swatchBrush.Freeze();
        SelectionColorSwatch.Background = swatchBrush;

        SelectionBoxStyler.ApplySettings(SelectionPreviewBox, previewSettings);
    }

    private AppSettings BuildAppearancePreviewSettings(string? overrideSelectionColor = null)
    {
        AiProvider primaryProvider = ReadSelectedPrimaryProvider();
        string rawPrimaryModelName = (PrimaryModelComboBox.Text ?? string.Empty).Trim();
        string resolvedPrimaryModelName = string.IsNullOrWhiteSpace(rawPrimaryModelName)
            ? AppSettings.GetDefaultModel(primaryProvider)
            : rawPrimaryModelName;

        string rawSelectionColor = overrideSelectionColor ?? (SelectionColorComboBox.Text ?? string.Empty).Trim();
        string resolvedSelectionColor = SelectionBoxStyler.TryParseHexColor(rawSelectionColor, out _)
            ? rawSelectionColor
            : AppSettings.DefaultSelectionOutlineColor;

        return _initialSettings with
        {
            PrimaryProvider = primaryProvider,
            PrimaryModelName = resolvedPrimaryModelName,
            Opacity = Math.Round(OpacitySlider.Value, 2),
            MaxWidth = (int)Math.Round(MaxWidthSlider.Value),
            FontSize = Math.Round(FontSizeSlider.Value, 1),
            CursorOffsetX = (int)Math.Round(OffsetXSlider.Value),
            CursorOffsetY = (int)Math.Round(OffsetYSlider.Value),
            Theme = ReadSelectedTheme(),
            ShowExplanation = ShowExplanationCheckBox.IsChecked == true,
            TransparentBackground = TransparentBackgroundCheckBox.IsChecked == true,
            SelectionOutlineStyle = ReadSelectedOutlineStyle(),
            SelectionOutlineColor = resolvedSelectionColor,
            SelectionOutlineThickness = Math.Round(SelectionThicknessSlider.Value, 2),
            SelectionOutlineOpacity = Math.Round(SelectionOpacitySlider.Value, 2),
            SelectionFillEnabled = SelectionFillCheckBox.IsChecked == true
        };
    }

    private AppSettings BuildUpdatedSettings(
        AiProvider primaryProvider,
        string primaryModelName,
        bool enableFallback,
        AiProvider fallbackProvider,
        string fallbackModelName,
        string selectionOutlineColor,
        HotkeyBinding captureHotkey,
        HotkeyBinding dismissHotkey,
        string updateRepository)
    {
        string encryptedApiKey = ProtectApiKey(ApiKeyPasswordBox.Password);
        string encryptedDeepSeekApiKey = ProtectApiKey(DeepSeekApiKeyPasswordBox.Password);
        string encryptedGitHubToken = ProtectApiKey(GitHubTokenPasswordBox.Password);

        return BuildAppearancePreviewSettings(selectionOutlineColor) with
        {
            PrimaryProvider = primaryProvider,
            PrimaryModelName = primaryModelName,
            EnableFallback = enableFallback,
            FallbackProvider = fallbackProvider,
            FallbackModelName = fallbackModelName,
            ThinkingLevel = ReadSelectedThinkingLevel(),
            CaptureHotkey = captureHotkey,
            DismissHotkey = dismissHotkey,
            EncryptedApiKey = encryptedApiKey,
            EncryptedDeepSeekApiKey = encryptedDeepSeekApiKey,
            UpdateRepository = updateRepository,
            EncryptedGitHubToken = encryptedGitHubToken
        };
    }

    private string ProtectApiKey(string? rawPassword)
    {
        string trimmedKey = (rawPassword ?? string.Empty).Trim();
        return string.IsNullOrEmpty(trimmedKey)
            ? string.Empty
            : _secretProtector.Protect(trimmedKey);
    }

    private AiProvider ReadSelectedPrimaryProvider() =>
        PrimaryProviderComboBox.SelectedItem is AiProvider provider ? provider : AiProvider.Gemini;

    private AiProvider ReadSelectedFallbackProvider() =>
        FallbackProviderComboBox.SelectedItem is AiProvider provider ? provider : AiProvider.DeepSeek;

    private OverlayTheme ReadSelectedTheme() =>
        ThemeComboBox.SelectedItem is OverlayTheme theme ? theme : OverlayTheme.Dark;

    private SelectionOutlineStyle ReadSelectedOutlineStyle() =>
        SelectionOutlineStyleComboBox.SelectedItem is SelectionOutlineStyle style
            ? style
            : SelectionOutlineStyle.Dashed;

    private ThinkingLevel ReadSelectedThinkingLevel() =>
        ThinkingLevelComboBox.SelectedItem is ThinkingLevel level ? level : ThinkingLevel.Low;

    private HotkeyBinding ReadCaptureHotkey()
    {
        KeyModifiers modifiers = KeyModifiers.None;
        if (CaptureCtrlCheckBox.IsChecked == true) modifiers |= KeyModifiers.Control;
        if (CaptureAltCheckBox.IsChecked == true) modifiers |= KeyModifiers.Alt;
        if (CaptureShiftCheckBox.IsChecked == true) modifiers |= KeyModifiers.Shift;

        int virtualKey = CaptureKeyComboBox.SelectedItem is HotkeyKeyOption option
            ? option.VirtualKey
            : HotkeyBinding.DefaultCapture.VirtualKey;

        return new HotkeyBinding(modifiers, virtualKey);
    }

    private HotkeyBinding ReadDismissHotkey()
    {
        KeyModifiers modifiers = KeyModifiers.None;
        if (DismissCtrlCheckBox.IsChecked == true) modifiers |= KeyModifiers.Control;
        if (DismissAltCheckBox.IsChecked == true) modifiers |= KeyModifiers.Alt;
        if (DismissShiftCheckBox.IsChecked == true) modifiers |= KeyModifiers.Shift;

        int virtualKey = DismissKeyComboBox.SelectedItem is HotkeyKeyOption option
            ? option.VirtualKey
            : HotkeyBinding.DefaultDismiss.VirtualKey;

        return new HotkeyBinding(modifiers, virtualKey);
    }

    private static string? ValidateInputs(
        AiProvider primaryProvider,
        string primaryModelName,
        bool enableFallback,
        AiProvider fallbackProvider,
        string fallbackModelName,
        string selectionOutlineColor,
        HotkeyBinding captureHotkey,
        HotkeyBinding dismissHotkey,
        string updateRepository)
    {
        if (string.IsNullOrWhiteSpace(primaryModelName))
        {
            return $"Please enter or select a {primaryProvider} primary model name.";
        }

        if (enableFallback && string.IsNullOrWhiteSpace(fallbackModelName))
        {
            return $"Please enter or select a {fallbackProvider} fallback model name.";
        }

        if (!SelectionBoxStyler.TryParseHexColor(selectionOutlineColor, out _))
        {
            return "Selection outline color must be a valid hex color (for example, #000000 or #38BDF8).";
        }

        if (captureHotkey.Modifiers == KeyModifiers.None || !captureHotkey.IsValid)
        {
            return "Capture Hotkey must include at least one modifier key (Ctrl, Alt, or Shift).";
        }

        if (dismissHotkey.Modifiers == KeyModifiers.None || !dismissHotkey.IsValid)
        {
            return "Dismiss Hotkey must include at least one modifier key (Ctrl, Alt, or Shift).";
        }

        if (captureHotkey == dismissHotkey)
        {
            return "Capture Hotkey and Dismiss Hotkey must be different.";
        }

        if (!string.IsNullOrWhiteSpace(updateRepository) && !IsValidRepositorySlug(updateRepository))
        {
            return "GitHub Repository must be in 'owner/repo' format (for example, BitMantis01/CheatSheet).";
        }

        return null;
    }

    private static bool IsValidRepositorySlug(string repository)
    {
        string[] parts = repository.Trim().Split('/');
        return parts.Length == 2
            && !string.IsNullOrWhiteSpace(parts[0])
            && !string.IsNullOrWhiteSpace(parts[1])
            && !parts[0].Contains(' ')
            && !parts[1].Contains(' ');
    }

    private static string FormatVersionTag(string version) =>
        version.StartsWith('v') || version.StartsWith('V') ? version : $"v{version}";

    private void ShowValidationError(string message)
    {
        ValidationText.Text = message;
        ValidationBanner.Visibility = WpfVisibility.Visible;
    }

    private void HideValidationError()
    {
        ValidationText.Text = string.Empty;
        ValidationBanner.Visibility = WpfVisibility.Collapsed;
    }

    private sealed record SelectionColorPreset(string DisplayName, string Hex)
    {
        public override string ToString() => Hex;
    }
}

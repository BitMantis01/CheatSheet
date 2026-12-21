using System.Windows.Threading;
using CheatSheet.Core.Interfaces;
using CheatSheet.Core.Models;
using WpfBrush = System.Windows.Media.Brush;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfRoutedEventArgs = System.Windows.RoutedEventArgs;
using WpfRoutedPropertyChangedDoubleEventArgs = System.Windows.RoutedPropertyChangedEventArgs<double>;
using WpfSelectionChangedEventArgs = System.Windows.Controls.SelectionChangedEventArgs;
using WpfSolidColorBrush = System.Windows.Media.SolidColorBrush;
using WpfTextBlock = System.Windows.Controls.TextBlock;
using WpfTextChangedEventArgs = System.Windows.Controls.TextChangedEventArgs;
using WpfUserControl = System.Windows.Controls.UserControl;
using WpfVisibility = System.Windows.Visibility;

namespace CheatSheet.App.UI.Views;

public partial class SettingsView : WpfUserControl
{
    private const int SavedNoticeDurationMilliseconds = 2400;

    private static readonly WpfBrush UnsavedBrush = CreateFrozenBrush(0xFB, 0xBF, 0x24);
    private static readonly WpfBrush SavedBrush = CreateFrozenBrush(0x2D, 0xD4, 0xBF);
    private static readonly WpfBrush MutedTextBrush = CreateFrozenBrush(0x94, 0xA3, 0xB8);
    private static readonly WpfBrush TestSuccessBrush = CreateFrozenBrush(0x34, 0xD3, 0x99);
    private static readonly WpfBrush TestErrorBrush = CreateFrozenBrush(0xF8, 0x71, 0x71);

    private static readonly IReadOnlyList<SelectionColorPreset> SelectionColorPresets =
    [
        new("Teal (#2DD4BF)", "#2DD4BF"),
        new("Black (#000000)", "#000000"),
        new("Dark Gray (#333333)", "#333333"),
        new("Gray (#666666)", "#666666"),
        new("White (#FFFFFF)", "#FFFFFF"),
        new("Cyan (#38BDF8)", "#38BDF8")
    ];

    private AppSettings _baselineSettings = new();
    private ISecretProtector? _secretProtector;
    private IOverlayPresenter? _overlayPresenter;
    private IStartupRegistrationService? _startupRegistrationService;
    private IAiVisionClient? _aiVisionClient;
    private Action<AppSettings>? _onSettingsSaved;
    private IAppLogger? _logger;

    private CancellationTokenSource? _mainTestCts;
    private CancellationTokenSource? _fallbackTestCts;
    private DispatcherTimer? _savedNoticeTimer;
    private FormSnapshot? _loadedSnapshot;
    private bool _isInitializing = true;
    private bool _isPreviewActive;
    private bool _hasUnsavedChanges;

    public SettingsView()
    {
        InitializeComponent();
        PopulateStaticChoices();
        Unloaded += OnSettingsViewUnloaded;
    }

    public void Initialize(
        AppSettings currentSettings,
        ISecretProtector secretProtector,
        IOverlayPresenter overlayPresenter,
        IStartupRegistrationService startupRegistrationService,
        Action<AppSettings> onSettingsSaved,
        IAppLogger? logger = null,
        IAiVisionClient? aiVisionClient = null)
    {
        _baselineSettings = currentSettings ?? throw new ArgumentNullException(nameof(currentSettings));
        _secretProtector = secretProtector ?? throw new ArgumentNullException(nameof(secretProtector));
        _overlayPresenter = overlayPresenter ?? throw new ArgumentNullException(nameof(overlayPresenter));
        _startupRegistrationService = startupRegistrationService
            ?? throw new ArgumentNullException(nameof(startupRegistrationService));
        _onSettingsSaved = onSettingsSaved ?? throw new ArgumentNullException(nameof(onSettingsSaved));
        _logger = logger;
        _aiVisionClient = aiVisionClient;

        LoadSettingsIntoControls(_baselineSettings);
    }

    public void ShowAiRoutingTab() => AiTabRadio.IsChecked = true;

    public void ShowOverlayTab() => OverlayTabRadio.IsChecked = true;

    public void ShowSystemTab() => SystemTabRadio.IsChecked = true;

    public void ShowFirstRunSetupNotice() =>
        SetupBanner.Visibility = WpfVisibility.Visible;

    public void HideFirstRunSetupNotice() =>
        SetupBanner.Visibility = WpfVisibility.Collapsed;

    public void StopLivePreview()
    {
        if (!_isPreviewActive)
        {
            return;
        }

        _isPreviewActive = false;
        LivePreviewToggle.IsChecked = false;
        LivePreviewToggle.Content = "Live Preview";
        _overlayPresenter?.HideAnswerOverlay();
        _overlayPresenter?.ApplySettings(_baselineSettings);
    }

    public void ReloadSettings(AppSettings settings)
    {
        _baselineSettings = settings ?? throw new ArgumentNullException(nameof(settings));
        if (_secretProtector is not null)
        {
            LoadSettingsIntoControls(_baselineSettings);
        }
    }

    public void SyncPromptMode(PromptMode mode)
    {
        PromptMode previousBaselineMode = _baselineSettings.PromptMode;
        _baselineSettings = _baselineSettings with { PromptMode = mode };

        if (_loadedSnapshot is null || ReadSelectedPromptMode() != previousBaselineMode)
        {
            return;
        }

        _isInitializing = true;
        try
        {
            PromptModeComboBox.SelectedItem = PromptModeOption.FindOrDefault(mode);
            UpdatePromptModeConditionalSections();
            _loadedSnapshot = _loadedSnapshot with { PromptMode = mode };
        }
        finally
        {
            _isInitializing = false;
        }

        RefreshLivePreviewSampleIfActive();
    }

    public void CancelActiveTests()
    {
        CancelAndDispose(ref _mainTestCts);
        CancelAndDispose(ref _fallbackTestCts);
        TestMainButton.IsEnabled = true;
        TestFallbackButton.IsEnabled = EnableFallbackCheckBox.IsChecked == true;
    }

    private static SolverResult CreatePreviewSampleResult(AppSettings previewSettings)
    {
        (string answer, string explanation) = previewSettings.PromptMode switch
        {
            PromptMode.Translate => (
                "Where is the nearest train station?",
                "Natural translation; 'nearest' matches the polite register of the source phrase."),
            PromptMode.CodeExplainer => (
                "Guard against null before dereferencing user.Profile.",
                "NullReferenceException occurs when user.Profile is missing; use user.Profile?.Name."),
            PromptMode.Summarize => (
                "Cache misses doubled latency during peak traffic.",
                "Read traffic saturated the DB after TTL expiry aligned across nodes; stagger jitter to resolve."),
            PromptMode.Custom => (
                "Sample custom output",
                "Headings and formatting update dynamically based on the selected Prompt Mode."),
            _ => (
                "39",
                "7 × 5 = 35, then 4 + 35 = 39.")
        };

        return SolverResult.Success(
            finalAnswer: answer,
            explanation: explanation,
            modelUsed: previewSettings.ResolvePrimaryModelName());
    }

    private void PopulateStaticChoices()
    {
        ThemeComboBox.ItemsSource = Enum.GetValues<OverlayTheme>();
        SelectionOutlineStyleComboBox.ItemsSource = Enum.GetValues<SelectionOutlineStyle>();
        SelectionColorComboBox.ItemsSource = SelectionColorPresets;
        PrimaryProviderComboBox.ItemsSource = ProviderOption.PrimaryChoices;
        FallbackProviderComboBox.ItemsSource = ProviderOption.FallbackChoices;
        PromptModeComboBox.ItemsSource = PromptModeOption.All;
        ThinkingLevelComboBox.ItemsSource = Enum.GetValues<ThinkingLevel>();
        CaptureKeyComboBox.ItemsSource = HotkeyKeyCatalog.SupportedKeys;
        DismissKeyComboBox.ItemsSource = HotkeyKeyCatalog.SupportedKeys;
    }

    private void LoadSettingsIntoControls(AppSettings settings)
    {
        _isInitializing = true;
        HideValidationError();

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
        PrimaryProviderComboBox.SelectedItem = ProviderOption.FindOrDefault(ProviderOption.PrimaryChoices, primaryProvider);
        PopulateModelPresets(PrimaryModelComboBox, primaryProvider, settings.ResolvePrimaryModelName());

        ThinkingLevelComboBox.SelectedItem = settings.ThinkingLevel;

        PromptMode promptMode = Enum.IsDefined(settings.PromptMode)
            ? settings.PromptMode
            : PromptMode.StudySolver;
        PromptModeComboBox.SelectedItem = PromptModeOption.FindOrDefault(promptMode);
        TranslateTargetLanguageTextBox.Text = string.IsNullOrWhiteSpace(settings.TranslateTargetLanguage)
            ? AppSettings.DefaultTranslateTargetLanguage
            : settings.TranslateTargetLanguage.Trim();
        CustomPromptTextBox.Text = settings.CustomPrompt ?? string.Empty;
        UpdatePromptModeConditionalSections();

        EnableFallbackCheckBox.IsChecked = settings.EnableFallback;
        AiProvider fallbackProvider = Enum.IsDefined(settings.FallbackProvider)
            ? settings.FallbackProvider
            : AiProvider.DeepSeek;
        FallbackProviderComboBox.SelectedItem = ProviderOption.FindOrDefault(ProviderOption.FallbackChoices, fallbackProvider);
        PopulateModelPresets(FallbackModelComboBox, fallbackProvider, settings.ResolveFallbackModelName());
        UpdateFallbackControlsEnabledState();

        OpenAiBaseUrlTextBox.Text = string.IsNullOrWhiteSpace(settings.OpenAiCompatibleBaseUrl)
            ? AppSettings.DefaultOpenAiCompatibleBaseUrl
            : settings.OpenAiCompatibleBaseUrl.Trim();

        ApiKeyPasswordBox.Password = _secretProtector?.Unprotect(settings.EncryptedApiKey) ?? string.Empty;
        DeepSeekApiKeyPasswordBox.Password = _secretProtector?.Unprotect(settings.EncryptedDeepSeekApiKey) ?? string.Empty;
        OpenAiCompatibleApiKeyPasswordBox.Password = _secretProtector?.Unprotect(settings.EncryptedOpenAiCompatibleApiKey) ?? string.Empty;

        ClearTestStatus(MainTestStatusText);
        ClearTestStatus(FallbackTestStatusText);

        LoadCaptureHotkey(settings.CaptureHotkey);
        LoadDismissHotkey(settings.DismissHotkey);
        AutoStartCheckBox.IsChecked = ReadAutoStartStateSafely();
        UpdateRepositoryTextBox.Text = string.IsNullOrWhiteSpace(settings.UpdateRepository)
            ? AppSettings.DefaultUpdateRepository
            : settings.UpdateRepository.Trim();
        GitHubTokenPasswordBox.Password = _secretProtector?.Unprotect(settings.EncryptedGitHubToken) ?? string.Empty;

        RefreshSliderLabels();
        RefreshSelectionPreview(outlineColor);
        _loadedSnapshot = CaptureCurrentSnapshot();
        SetUnsavedState(false);

        _isInitializing = false;
    }

    private void OnSubTabChecked(object sender, WpfRoutedEventArgs e)
    {
        if (AiTabPanel is null || OverlayTabPanel is null || SystemTabPanel is null)
        {
            return;
        }

        AiTabPanel.Visibility = AiTabRadio.IsChecked == true ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        OverlayTabPanel.Visibility = OverlayTabRadio.IsChecked == true ? WpfVisibility.Visible : WpfVisibility.Collapsed;
        SystemTabPanel.Visibility = SystemTabRadio.IsChecked == true ? WpfVisibility.Visible : WpfVisibility.Collapsed;
    }

    private void OnPrimaryProviderChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        AiProvider selectedProvider = ReadSelectedPrimaryProvider();
        PopulateModelPresets(PrimaryModelComboBox, selectedProvider, AppSettings.GetDefaultModel(selectedProvider));
        ClearTestStatus(MainTestStatusText);
        MarkUnsaved();
        RefreshLivePreviewSampleIfActive();
    }

    private void OnPromptModeChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdatePromptModeConditionalSections();
        MarkUnsaved();
        RefreshLivePreviewSampleIfActive();
    }

    private void OnEndpointPresetClicked(object sender, WpfRoutedEventArgs e)
    {
        if (sender is not WpfButton { Tag: string presetKey })
        {
            return;
        }

        if (AppSettings.PresetOpenAiCompatibleEndpoints.TryGetValue(presetKey, out string? baseUrl))
        {
            OpenAiBaseUrlTextBox.Text = baseUrl;
            HideValidationError();
            MarkUnsaved();
        }
    }

    private void OnTestMainClicked(object sender, WpfRoutedEventArgs e)
    {
        AiProvider provider = ReadSelectedPrimaryProvider();
        string modelName = (PrimaryModelComboBox.Text ?? string.Empty).Trim();
        _ = RunConnectionTestAsync(
            provider,
            modelName,
            TestMainButton,
            MainTestStatusText,
            isFallback: false);
    }

    private void OnTestFallbackClicked(object sender, WpfRoutedEventArgs e)
    {
        AiProvider provider = ReadSelectedFallbackProvider();
        string modelName = (FallbackModelComboBox.Text ?? string.Empty).Trim();
        _ = RunConnectionTestAsync(
            provider,
            modelName,
            TestFallbackButton,
            FallbackTestStatusText,
            isFallback: true);
    }

    private void OnSettingsViewUnloaded(object sender, WpfRoutedEventArgs e) =>
        CancelActiveTests();

    private void OnPrimaryModelChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        MarkUnsaved();
        RefreshLivePreviewSampleIfActive();
    }

    private void OnPrimaryModelTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        MarkUnsaved();
        RefreshLivePreviewSampleIfActive();
    }

    private void OnEnableFallbackChanged(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateFallbackControlsEnabledState();
        MarkUnsaved();
    }

    private void OnFallbackProviderChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        AiProvider selectedProvider = ReadSelectedFallbackProvider();
        PopulateModelPresets(FallbackModelComboBox, selectedProvider, AppSettings.GetDefaultModel(selectedProvider));
        ClearTestStatus(FallbackTestStatusText);
        MarkUnsaved();
    }

    private void OnAppearanceSliderChanged(object sender, WpfRoutedPropertyChangedDoubleEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSliderLabels();
        MarkUnsaved();
        UpdateLivePreviewIfActive();
    }

    private void OnAppearanceComboChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        MarkUnsaved();
        UpdateLivePreviewIfActive();
    }

    private void OnAppearanceCheckChanged(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        MarkUnsaved();
        UpdateLivePreviewIfActive();
    }

    private void OnSelectionStyleComboChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSelectionPreview();
        MarkUnsaved();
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
            MarkUnsaved();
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
        MarkUnsaved();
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
        MarkUnsaved();
        UpdateLivePreviewIfActive();
    }

    private void OnSelectionCheckChanged(object sender, WpfRoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshSelectionPreview();
        MarkUnsaved();
        UpdateLivePreviewIfActive();
    }

    private void OnInputSelectionChanged(object sender, WpfSelectionChangedEventArgs e)
    {
        if (!_isInitializing)
        {
            MarkUnsaved();
        }
    }

    private void OnInputTextChanged(object sender, WpfTextChangedEventArgs e)
    {
        if (!_isInitializing)
        {
            MarkUnsaved();
        }
    }

    private void OnInputCheckChanged(object sender, WpfRoutedEventArgs e)
    {
        if (!_isInitializing)
        {
            MarkUnsaved();
        }
    }

    private void OnPasswordChanged(object sender, WpfRoutedEventArgs e)
    {
        if (!_isInitializing)
        {
            MarkUnsaved();
        }
    }

    private void OnLivePreviewChecked(object sender, WpfRoutedEventArgs e) =>
        StartLivePreview();

    private void OnLivePreviewUnchecked(object sender, WpfRoutedEventArgs e) =>
        StopLivePreview();

    private void OnDiscardClicked(object sender, WpfRoutedEventArgs e)
    {
        StopLivePreview();
        LoadSettingsIntoControls(_baselineSettings);
    }

    private void OnSaveClicked(object sender, WpfRoutedEventArgs e)
    {
        if (_secretProtector is null || _onSettingsSaved is null)
        {
            return;
        }

        HotkeyBinding captureHotkey = ReadCaptureHotkey();
        HotkeyBinding dismissHotkey = ReadDismissHotkey();
        AiProvider primaryProvider = ReadSelectedPrimaryProvider();
        string primaryModelName = (PrimaryModelComboBox.Text ?? string.Empty).Trim();
        bool enableFallback = EnableFallbackCheckBox.IsChecked == true;
        AiProvider fallbackProvider = ReadSelectedFallbackProvider();
        string rawFallbackModelName = (FallbackModelComboBox.Text ?? string.Empty).Trim();
        string selectionOutlineColor = (SelectionColorComboBox.Text ?? string.Empty).Trim();
        string rawUpdateRepository = (UpdateRepositoryTextBox.Text ?? string.Empty).Trim();
        string rawBaseUrl = (OpenAiBaseUrlTextBox.Text ?? string.Empty).Trim();
        string openAiBaseUrl = string.IsNullOrWhiteSpace(rawBaseUrl)
            ? AppSettings.DefaultOpenAiCompatibleBaseUrl
            : rawBaseUrl;
        PromptMode promptMode = ReadSelectedPromptMode();
        string rawTargetLanguage = (TranslateTargetLanguageTextBox.Text ?? string.Empty).Trim();
        string translateTargetLanguage = string.IsNullOrWhiteSpace(rawTargetLanguage)
            ? AppSettings.DefaultTranslateTargetLanguage
            : rawTargetLanguage;
        string customPrompt = CustomPromptTextBox.Text ?? string.Empty;

        string? validationError = ValidateInputs(
            primaryProvider,
            primaryModelName,
            enableFallback,
            fallbackProvider,
            rawFallbackModelName,
            openAiBaseUrl,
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
            promptMode,
            translateTargetLanguage,
            customPrompt,
            enableFallback,
            fallbackProvider,
            fallbackModelName,
            openAiBaseUrl,
            selectionOutlineColor,
            captureHotkey,
            dismissHotkey,
            updateRepository);

        _baselineSettings = updatedSettings;
        _loadedSnapshot = CaptureCurrentSnapshot();
        _onSettingsSaved(updatedSettings);
        ApplyAutoStartSettingSafely(AutoStartCheckBox.IsChecked == true);

        bool hasUsableRoute = HasConfiguredCredentialOrLocalEndpoint(primaryProvider, openAiBaseUrl)
            || (enableFallback && HasConfiguredCredentialOrLocalEndpoint(fallbackProvider, openAiBaseUrl));
        if (hasUsableRoute)
        {
            HideFirstRunSetupNotice();
        }

        SetUnsavedState(false);
        ShowSavedNotice();
    }

    private void StartLivePreview()
    {
        if (_overlayPresenter is null)
        {
            return;
        }

        _isPreviewActive = true;
        LivePreviewToggle.Content = "Stop Preview";
        AppSettings previewSettings = BuildAppearancePreviewSettings();
        _overlayPresenter.ShowResult(CreatePreviewSampleResult(previewSettings), previewSettings);
    }

    private void UpdateLivePreviewIfActive(string? overrideSelectionColor = null)
    {
        if (!_isPreviewActive || _overlayPresenter is null)
        {
            return;
        }

        _overlayPresenter.ApplySettings(BuildAppearancePreviewSettings(overrideSelectionColor));
    }

    private void RefreshLivePreviewSampleIfActive()
    {
        if (!_isPreviewActive || _overlayPresenter is null)
        {
            return;
        }

        AppSettings previewSettings = BuildAppearancePreviewSettings();
        _overlayPresenter.ShowResult(CreatePreviewSampleResult(previewSettings), previewSettings);
    }

    private void MarkUnsaved()
    {
        bool isDirty = _loadedSnapshot is not null && CaptureCurrentSnapshot() != _loadedSnapshot;
        SetUnsavedState(isDirty);
    }

    private FormSnapshot CaptureCurrentSnapshot() =>
        new(
            PrimaryProvider: ReadSelectedPrimaryProvider(),
            PrimaryModel: (PrimaryModelComboBox.Text ?? string.Empty).Trim(),
            ThinkingLevel: ReadSelectedThinkingLevel(),
            PromptMode: ReadSelectedPromptMode(),
            TranslateTargetLanguage: (TranslateTargetLanguageTextBox.Text ?? string.Empty).Trim(),
            CustomPrompt: CustomPromptTextBox.Text ?? string.Empty,
            EnableFallback: EnableFallbackCheckBox.IsChecked == true,
            FallbackProvider: ReadSelectedFallbackProvider(),
            FallbackModel: (FallbackModelComboBox.Text ?? string.Empty).Trim(),
            OpenAiCompatibleBaseUrl: (OpenAiBaseUrlTextBox.Text ?? string.Empty).Trim(),
            GeminiApiKey: ApiKeyPasswordBox.Password ?? string.Empty,
            DeepSeekApiKey: DeepSeekApiKeyPasswordBox.Password ?? string.Empty,
            OpenAiCompatibleApiKey: OpenAiCompatibleApiKeyPasswordBox.Password ?? string.Empty,
            Opacity: Math.Round(OpacitySlider.Value, 2),
            MaxWidth: (int)Math.Round(MaxWidthSlider.Value),
            FontSize: Math.Round(FontSizeSlider.Value, 1),
            OffsetX: (int)Math.Round(OffsetXSlider.Value),
            OffsetY: (int)Math.Round(OffsetYSlider.Value),
            Theme: ReadSelectedTheme(),
            TransparentBackground: TransparentBackgroundCheckBox.IsChecked == true,
            ShowExplanation: ShowExplanationCheckBox.IsChecked == true,
            SelectionStyle: ReadSelectedOutlineStyle(),
            SelectionColor: (SelectionColorComboBox.Text ?? string.Empty).Trim(),
            SelectionThickness: Math.Round(SelectionThicknessSlider.Value, 2),
            SelectionOpacity: Math.Round(SelectionOpacitySlider.Value, 2),
            SelectionFill: SelectionFillCheckBox.IsChecked == true,
            CaptureHotkey: ReadCaptureHotkey(),
            DismissHotkey: ReadDismissHotkey(),
            AutoStart: AutoStartCheckBox.IsChecked == true,
            UpdateRepository: (UpdateRepositoryTextBox.Text ?? string.Empty).Trim(),
            GitHubToken: GitHubTokenPasswordBox.Password ?? string.Empty);

    private void SetUnsavedState(bool hasUnsaved)
    {
        _hasUnsavedChanges = hasUnsaved;
        DiscardButton.IsEnabled = hasUnsaved;

        if (hasUnsaved)
        {
            _savedNoticeTimer?.Stop();
            StatusDot.Fill = UnsavedBrush;
            StatusDot.Visibility = WpfVisibility.Visible;
            SaveStatusText.Text = "Unsaved changes";
            SaveStatusText.Foreground = MutedTextBrush;
        }
        else if (_savedNoticeTimer is null || !_savedNoticeTimer.IsEnabled)
        {
            StatusDot.Visibility = WpfVisibility.Collapsed;
            SaveStatusText.Text = string.Empty;
        }
    }

    private void ShowSavedNotice()
    {
        _savedNoticeTimer?.Stop();
        StatusDot.Fill = SavedBrush;
        StatusDot.Visibility = WpfVisibility.Visible;
        SaveStatusText.Text = "Settings saved";
        SaveStatusText.Foreground = SavedBrush;

        _savedNoticeTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(SavedNoticeDurationMilliseconds),
            DispatcherPriority.Background,
            (sender, _) =>
            {
                if (sender is DispatcherTimer timer)
                {
                    timer.Stop();
                }

                if (!_hasUnsavedChanges)
                {
                    StatusDot.Visibility = WpfVisibility.Collapsed;
                    SaveStatusText.Text = string.Empty;
                }
            },
            Dispatcher);
        _savedNoticeTimer.Start();
    }

    private void UpdateFallbackControlsEnabledState()
    {
        bool enabled = EnableFallbackCheckBox.IsChecked == true;
        FallbackProviderComboBox.IsEnabled = enabled;
        FallbackModelComboBox.IsEnabled = enabled;
        TestFallbackButton.IsEnabled = enabled && _fallbackTestCts is null;
    }

    private void UpdatePromptModeConditionalSections()
    {
        PromptMode mode = ReadSelectedPromptMode();
        TranslateTargetLanguageSection.Visibility = mode == PromptMode.Translate
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
        CustomPromptSection.Visibility = mode == PromptMode.Custom
            ? WpfVisibility.Visible
            : WpfVisibility.Collapsed;
    }

    private async Task RunConnectionTestAsync(
        AiProvider provider,
        string rawModelName,
        WpfButton testButton,
        WpfTextBlock statusText,
        bool isFallback)
    {
        if (_aiVisionClient is null)
        {
            ShowTestStatus(statusText, "Connection testing is unavailable.", TestErrorBrush);
            return;
        }

        string resolvedModel = string.IsNullOrWhiteSpace(rawModelName)
            ? AppSettings.GetDefaultModel(provider)
            : rawModelName.Trim();
        string baseUrl = (OpenAiBaseUrlTextBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            baseUrl = AppSettings.DefaultOpenAiCompatibleBaseUrl;
        }

        string apiKey = ReadPlaintextApiKey(provider);
        AppSettings transientSettings = _baselineSettings with
        {
            OpenAiCompatibleBaseUrl = baseUrl,
            ThinkingLevel = ReadSelectedThinkingLevel()
        };

        var cts = new CancellationTokenSource();
        if (isFallback)
        {
            CancelAndDispose(ref _fallbackTestCts);
            _fallbackTestCts = cts;
        }
        else
        {
            CancelAndDispose(ref _mainTestCts);
            _mainTestCts = cts;
        }

        testButton.IsEnabled = false;
        ShowTestStatus(statusText, "Testing…", MutedTextBrush);

        try
        {
            ConnectionTestResult result = await _aiVisionClient.TestConnectionAsync(
                provider,
                resolvedModel,
                transientSettings,
                apiKey,
                cts.Token);

            if (cts.IsCancellationRequested)
            {
                return;
            }

            if (result.IsSuccess)
            {
                ShowTestStatus(statusText, $"Connected ({result.LatencyMs} ms)", TestSuccessBrush);
            }
            else
            {
                string detail = string.IsNullOrWhiteSpace(result.Message)
                    ? "Connection failed."
                    : result.Message.Trim();
                ShowTestStatus(statusText, detail, TestErrorBrush);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by another test or view unload.
        }
        catch (Exception ex)
        {
            if (!cts.IsCancellationRequested)
            {
                ShowTestStatus(statusText, ex.Message, TestErrorBrush);
            }
        }
        finally
        {
            bool isCurrent = isFallback
                ? ReferenceEquals(_fallbackTestCts, cts)
                : ReferenceEquals(_mainTestCts, cts);
            if (isCurrent)
            {
                if (isFallback)
                {
                    _fallbackTestCts = null;
                    testButton.IsEnabled = EnableFallbackCheckBox.IsChecked == true;
                }
                else
                {
                    _mainTestCts = null;
                    testButton.IsEnabled = true;
                }
            }

            cts.Dispose();
        }
    }

    private string ReadPlaintextApiKey(AiProvider provider) =>
        provider switch
        {
            AiProvider.Gemini => (ApiKeyPasswordBox.Password ?? string.Empty).Trim(),
            AiProvider.DeepSeek => (DeepSeekApiKeyPasswordBox.Password ?? string.Empty).Trim(),
            AiProvider.OpenAiCompatible => (OpenAiCompatibleApiKeyPasswordBox.Password ?? string.Empty).Trim(),
            _ => string.Empty
        };

    private bool HasConfiguredCredentialOrLocalEndpoint(AiProvider provider, string openAiBaseUrl) =>
        (provider == AiProvider.OpenAiCompatible && AppSettings.IsLocalEndpoint(openAiBaseUrl))
        || !string.IsNullOrWhiteSpace(ReadPlaintextApiKey(provider));

    private static void ShowTestStatus(WpfTextBlock statusText, string message, WpfBrush brush)
    {
        statusText.Text = message;
        statusText.Foreground = brush;
        statusText.Visibility = WpfVisibility.Visible;
    }

    private static void ClearTestStatus(WpfTextBlock statusText)
    {
        statusText.Text = string.Empty;
        statusText.Visibility = WpfVisibility.Collapsed;
    }

    private static void CancelAndDispose(ref CancellationTokenSource? cts)
    {
        CancellationTokenSource? current = cts;
        cts = null;
        if (current is null)
        {
            return;
        }

        try
        {
            current.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            current.Dispose();
        }
    }

    private bool ReadAutoStartStateSafely()
    {
        if (_startupRegistrationService is null)
        {
            return false;
        }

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

    private void ApplyAutoStartSettingSafely(bool enableAutoStart)
    {
        if (_startupRegistrationService is null)
        {
            return;
        }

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
            ShowValidationError($"Settings saved, but Windows startup registration could not be updated: {ex.Message}");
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

    private static void PopulateModelPresets(WpfComboBox comboBox, AiProvider provider, string modelText)
    {
        comboBox.ItemsSource = AppSettings.GetPresetModels(provider);
        comboBox.Text = string.IsNullOrWhiteSpace(modelText)
            ? AppSettings.GetDefaultModel(provider)
            : modelText.Trim();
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

        return _baselineSettings with
        {
            PrimaryProvider = primaryProvider,
            PrimaryModelName = resolvedPrimaryModelName,
            PromptMode = ReadSelectedPromptMode(),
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
        PromptMode promptMode,
        string translateTargetLanguage,
        string customPrompt,
        bool enableFallback,
        AiProvider fallbackProvider,
        string fallbackModelName,
        string openAiCompatibleBaseUrl,
        string selectionOutlineColor,
        HotkeyBinding captureHotkey,
        HotkeyBinding dismissHotkey,
        string updateRepository)
    {
        string encryptedApiKey = ProtectApiKey(ApiKeyPasswordBox.Password);
        string encryptedDeepSeekApiKey = ProtectApiKey(DeepSeekApiKeyPasswordBox.Password);
        string encryptedOpenAiCompatibleApiKey = ProtectApiKey(OpenAiCompatibleApiKeyPasswordBox.Password);
        string encryptedGitHubToken = ProtectApiKey(GitHubTokenPasswordBox.Password);

        return BuildAppearancePreviewSettings(selectionOutlineColor) with
        {
            PrimaryProvider = primaryProvider,
            PrimaryModelName = primaryModelName,
            PromptMode = promptMode,
            TranslateTargetLanguage = translateTargetLanguage,
            CustomPrompt = customPrompt,
            EnableFallback = enableFallback,
            FallbackProvider = fallbackProvider,
            FallbackModelName = fallbackModelName,
            OpenAiCompatibleBaseUrl = openAiCompatibleBaseUrl,
            ThinkingLevel = ReadSelectedThinkingLevel(),
            CaptureHotkey = captureHotkey,
            DismissHotkey = dismissHotkey,
            EncryptedApiKey = encryptedApiKey,
            EncryptedDeepSeekApiKey = encryptedDeepSeekApiKey,
            EncryptedOpenAiCompatibleApiKey = encryptedOpenAiCompatibleApiKey,
            UpdateRepository = updateRepository,
            EncryptedGitHubToken = encryptedGitHubToken
        };
    }

    private string ProtectApiKey(string? rawPassword)
    {
        string trimmedKey = (rawPassword ?? string.Empty).Trim();
        return string.IsNullOrEmpty(trimmedKey) || _secretProtector is null
            ? string.Empty
            : _secretProtector.Protect(trimmedKey);
    }

    private AiProvider ReadSelectedPrimaryProvider() =>
        PrimaryProviderComboBox.SelectedItem is ProviderOption option ? option.Provider : AiProvider.Gemini;

    private AiProvider ReadSelectedFallbackProvider() =>
        FallbackProviderComboBox.SelectedItem is ProviderOption option ? option.Provider : AiProvider.DeepSeek;

    private PromptMode ReadSelectedPromptMode() =>
        PromptModeComboBox.SelectedItem is PromptModeOption option ? option.Mode : PromptMode.StudySolver;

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
        string openAiBaseUrl,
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

        bool usesOpenAiCompatible = primaryProvider == AiProvider.OpenAiCompatible
            || (enableFallback && fallbackProvider == AiProvider.OpenAiCompatible);
        if (usesOpenAiCompatible && !IsValidHttpUrl(openAiBaseUrl))
        {
            return "OpenAI-Compatible Base URL must be a valid http:// or https:// URL (for example, http://localhost:11434/v1).";
        }

        if (!SelectionBoxStyler.TryParseHexColor(selectionOutlineColor, out _))
        {
            return "Selection outline color must be a valid hex color (for example, #2DD4BF or #000000).";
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

    private static bool IsValidHttpUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static bool IsValidRepositorySlug(string repository)
    {
        string[] parts = repository.Trim().Split('/');
        return parts.Length == 2
            && !string.IsNullOrWhiteSpace(parts[0])
            && !string.IsNullOrWhiteSpace(parts[1])
            && !parts[0].Contains(' ')
            && !parts[1].Contains(' ');
    }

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

    private static WpfSolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new WpfSolidColorBrush(WpfColor.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private sealed record SelectionColorPreset(string DisplayName, string Hex)
    {
        public override string ToString() => Hex;
    }

    private sealed record FormSnapshot(
        AiProvider PrimaryProvider,
        string PrimaryModel,
        ThinkingLevel ThinkingLevel,
        PromptMode PromptMode,
        string TranslateTargetLanguage,
        string CustomPrompt,
        bool EnableFallback,
        AiProvider FallbackProvider,
        string FallbackModel,
        string OpenAiCompatibleBaseUrl,
        string GeminiApiKey,
        string DeepSeekApiKey,
        string OpenAiCompatibleApiKey,
        double Opacity,
        int MaxWidth,
        double FontSize,
        int OffsetX,
        int OffsetY,
        OverlayTheme Theme,
        bool TransparentBackground,
        bool ShowExplanation,
        SelectionOutlineStyle SelectionStyle,
        string SelectionColor,
        double SelectionThickness,
        double SelectionOpacity,
        bool SelectionFill,
        HotkeyBinding CaptureHotkey,
        HotkeyBinding DismissHotkey,
        bool AutoStart,
        string UpdateRepository,
        string GitHubToken);
}

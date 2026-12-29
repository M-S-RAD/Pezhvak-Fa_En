using System.Windows;
using System.Windows.Threading;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using Brush = System.Windows.Media.Brush;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;
using Pezhvak.App.Views;

namespace Pezhvak.App;

public partial class MainWindow : Window, IAppHost
{
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly SoundLibrary _sounds;
    private readonly AudioEngine _audio;
    private readonly KeyboardLayoutService _layouts;
    private readonly AppLog _log;
    private readonly Action _exitApp;

    private readonly HomeView _home;
    private readonly ExtrasPage _extras;
        private readonly SoundsPage _soundsPage;
        private readonly BehaviorPage _behaviorPage;
        private readonly LayoutsPage _layoutsPage;
        private readonly TypingDetectionService _typing;

    private void ChangeTheme(object sender, RoutedEventArgs e)
    {
        _settings.Theme = _settings.NextTheme();
        ApplyTheme();
        SaveSettings();
    }

    private void ApplyTheme()
    {
        Appearance.Apply(this, _settings.Theme);
        (ThemeGlyph.Text, ThemeLabel.Text) = _settings.Theme switch
        {
            "Light" => ("\uE706", "روشن"),
            "Dark" => ("\uE708", "تاریک"),
            _ => ("\uE7F4", "خودکار")
        };
        ThemeButton.ToolTip = _settings.Theme switch
        {
            "Light" => "تغییر به تم تاریک",
            "Dark" => "هماهنگی با تم ویندوز",
            _ => "هماهنگ با ویندوز؛ کلیک برای تم روشن"
        };
        System.Windows.Automation.AutomationProperties.SetName(ThemeButton, "تم: " + ThemeLabel.Text);
    }

    private void SystemChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(() => { if (_settings.Theme == "Auto") ApplyTheme(); });
    }

    private uint _currentHkl;
    private string _currentName = "—";
    private LanguageProfile? _currentProfile;
    private DateTime? _lastChange;

    public event Action<bool>? AudioStateChanged;
    public event Action? DetectionStateChanged;

    public MainWindow(
        AppSettings settings,
        SettingsService settingsService,
        SoundLibrary sounds,
        AudioEngine audio,
        KeyboardLayoutService layouts,
                TypingDetectionService typing,
                AppLog log,
                Action exitApp)
    {
        _settings = settings;
        _settingsService = settingsService;
        _sounds = sounds;
        _audio = audio;
        _layouts = layouts;
                _typing = typing;
                _log = log;
        _exitApp = exitApp;

        InitializeComponent();
        ApplyTheme();
        SourceInitialized += (_, _) => ApplyTheme();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += SystemChanged;
        Dispatcher.ShutdownStarted += (_, _) => Microsoft.Win32.SystemEvents.UserPreferenceChanged -= SystemChanged;
        IsVisibleChanged += (_, _) => { if (!IsVisible) NoticeHost.Content = null; };

        VersionLabel.Text = $"نسخه {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";

        // Use the executable/application ICO for the native taskbar/window icon;
        // the XAML PNG remains only a fallback if icon extraction is unavailable.
        var windowIcon = AppIcon.LoadWindowIcon();
        if (windowIcon is not null)
            Icon = windowIcon;

        _home = new HomeView(this);
        _soundsPage = new SoundsPage(this);
        _behaviorPage = new BehaviorPage(this);
        _layoutsPage = new LayoutsPage(this);

        PageHost.Children.Add(_home);
        PageHost.Children.Add(_soundsPage);
        PageHost.Children.Add(_behaviorPage);
        PageHost.Children.Add(_layoutsPage);
        _extras = new ExtrasPage(this);
        PageHost.Children.Add(_extras);

        ShowPage("home");

        _layouts.Changed += OnLayoutChanged;
        ShowCurrentLayout();
    }

    public AppSettings Settings => _settings;

    public SoundLibrary Sounds => _sounds;

    public AudioEngine Audio => _audio;

    public KeyboardLayoutService Layouts => _layouts;

    public AppLog Log => _log;

    public void SaveSettings() => _settingsService.Save(_settings);

    public void RefreshHome() => _home.Refresh();

    public void ShowToast(string message, bool isError = false)
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
        {
            Notice.ShowMessage(message, isError);
            return;
        }
        if (NoticeHost.Content is NoticeCard previous) previous.Stop();
        var card = new NoticeCard(message, isError);
        NoticeHost.Content = card;
        card.Play(() => { if (NoticeHost.Content == card) NoticeHost.Content = null; });
    }

    public void SetLanguageDetectionEnabled(bool enabled)
    {
        _settings.LanguageDetectionEnabled = enabled;
        UpdateAudioOutputEnabled();
        SaveSettings();
        RefreshHome();
        AudioStateChanged?.Invoke(_settings.LanguageDetectionEnabled);
        DetectionStateChanged?.Invoke();
    }

    // 1.2.1 compatibility alias: AudioEnabled was the language-change switch,
    // not an independent master mute in the corrected detection model.
    public void SetAudioEnabled(bool enabled) => SetLanguageDetectionEnabled(enabled);

    public bool SetTypingDetectionEnabled(bool enabled)
    {
        bool previous = _settings.TypingDetectionEnabled;

        // Set the gate and prepare output before installing the hook. Otherwise the
        // first key can arrive while the old setting still suppresses its sound.
        _settings.TypingDetectionEnabled = enabled;
        UpdateAudioOutputEnabled();
        if (!ApplyCues())
        {
            _settings.TypingDetectionEnabled = previous;
            UpdateAudioOutputEnabled();
            return false;
        }

        SaveSettings();
        RefreshHome();
        DetectionStateChanged?.Invoke();
        return true;
    }

    internal bool CapturingShortcut => IsActive && (_home.Capturing || _extras.Capturing);

    internal bool ApplyCues()
    {
        var matcher = new ShortcutMatcher();
        foreach (var item in _settings.ShortcutSounds)
            if (item.Enabled && item.Shortcut != _settings.CorrectionShortcut &&
                CorrectionController.Parse(item.Shortcut, out var key, out var modifiers))
                matcher.Add(System.Windows.Input.KeyInterop.VirtualKeyFromKey(key), (int)modifiers, item.Id);
        if (!_typing.ConfigureCues(matcher, _settings.TypingDetectionEnabled)) return false;
        UpdateAudioOutputEnabled();
        return true;
    }

    private void UpdateAudioOutputEnabled()
        => _audio.SetEnabled(_settings.BackgroundAudioEnabled);

    public void ExitApp() => _exitApp();

    public void ShowWindow()
    {
        if (!IsVisible)
            Show();

        if (WindowState == System.Windows.WindowState.Minimized)
            WindowState = System.Windows.WindowState.Normal;
        Activate();
    }

    private void ShowPage(string key)
    {
        if (key == "sounds")
            _soundsPage.Refresh();

        _home.Visibility = key == "home" ? Visibility.Visible : Visibility.Collapsed;
        _soundsPage.Visibility = key == "sounds" ? Visibility.Visible : Visibility.Collapsed;
        _behaviorPage.Visibility = key == "behavior" ? Visibility.Visible : Visibility.Collapsed;
        _layoutsPage.Visibility = key == "layouts" ? Visibility.Visible : Visibility.Collapsed;

        _extras.Visibility = key == "extras" ? Visibility.Visible : Visibility.Collapsed;

        Button? selected = key switch
        {
            "home" => NavHome,
                        "sounds" => NavSounds,
                        "behavior" => NavBehavior,
            "extras" => NavExtras,
            _ => NavLayouts
        };

        PageName.Text = key == "home" ? "خانه" : System.Windows.Automation.AutomationProperties.GetName(selected!);
        PageScroll.ScrollToTop();
        SelectNav(selected);
    }

    private void SelectNav(Button? selected)
    {
        Button[] all = { NavHome, NavSounds, NavBehavior, NavLayouts, NavExtras };
        foreach (var button in all)
        {
            button.ClearValue(BackgroundProperty);
            button.ClearValue(ForegroundProperty);
            button.FontWeight = FontWeights.Normal;
        }

        if (selected is null)
            return;

        selected.SetResourceReference(BackgroundProperty, "PrimaryLightBrush");
        selected.SetResourceReference(ForegroundProperty, "PrimaryDarkBrush");
        selected.FontWeight = FontWeights.SemiBold;
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
            ShowPage(key);
    }

    private void OnLayoutChanged(object? sender, LayoutChangedEventArgs e)
        {
            var profile = LayoutResolver.Resolve(e.Hkl, _settings.LanguageProfiles);
            _currentHkl = e.Hkl;
            _currentName = e.DisplayName;
            _currentProfile = profile;
            _lastChange = e.DetectedAt;

            // Language changes are immediate and independent of typing state. The
            // audio play happens here, on the detector thread; only UI refresh is
            // dispatched. The typing consumer is told about this transition so the
            // same transition cannot also emit a typing sound.
            if (_settings.LanguageDetectionEnabled && profile is not null)
            {
                bool started = false;
                _typing.BeginLanguageTransition(e.Version);
                try
                {
                    started = _audio.PlayProfile(profile, "language-change", e.DetectedAt);
                    if (started)
                        _log.Info($"درخواست صدای تغییر زبان {profile.DisplayName} برای 0x{e.Hkl:X8} ثبت شد.");
                    else
                        _log.Warning($"پخش صدای تغییر زبان {profile.DisplayName} برای 0x{e.Hkl:X8} ممکن نشد.");
                }
                finally
                {
                    _typing.EndLanguageTransition(e.Version, started ? profile.Id : null);
                }
            }

            Dispatcher.BeginInvoke(() =>
            {
                _home.Update(e.Hkl, e.DisplayName, profile, e.DetectedAt);
                _log.Info($"Layout 0x{e.Hkl:X8} ({e.DisplayName}) -> {(profile is null ? "بدون صدا" : profile.DisplayName)}");
            });
        }

    public void ShowCurrentLayout()
        {
            uint hkl = _layouts.CurrentHkl();
            string name = hkl == 0 ? "—" : _layouts.DisplayName(hkl);
            var profile = LayoutResolver.Resolve(hkl, _settings.LanguageProfiles);
            _home.Update(hkl, name, profile, null);
            _log.Info($"Initial layout 0x{hkl:X8} ({name}) -> {(profile is null ? "بدون صدا" : profile.DisplayName)}");
        }

        }
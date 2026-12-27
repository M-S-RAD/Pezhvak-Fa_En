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
        private readonly SoundsPage _soundsPage;
        private readonly BehaviorPage _behaviorPage;
        private readonly LayoutsPage _layoutsPage;
        private readonly TypingDetectionService _typing;

    private readonly DispatcherTimer _toastTimer;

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

        ShowPage("home");

        _layouts.Changed += OnLayoutChanged;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastText.Text = string.Empty;
        };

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
        ToastText.Text = message;
        ToastText.Foreground = (Brush)Application.Current.Resources[isError ? "DangerBrush" : "SuccessBrush"];
        _toastTimer.Stop();
        _toastTimer.Start();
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
        if (!_typing.SetEnabled(enabled))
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

    private void UpdateAudioOutputEnabled()
        => _audio.SetEnabled(_settings.BackgroundAudioEnabled);

    public void ExitApp() => _exitApp();

    public void ShowWindow()
    {
        if (!IsVisible)
            Show();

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

        Button? selected = key switch
        {
            "home" => NavHome,
                        "sounds" => NavSounds,
                        "behavior" => NavBehavior,
            _ => NavLayouts
        };

        SelectNav(selected);
    }

    private void SelectNav(Button? selected)
    {
        Button[] all = { NavHome, NavSounds, NavBehavior, NavLayouts };
        foreach (var button in all)
        {
            button.Background = null;
            button.Foreground = (Brush)Application.Current.Resources["TextBrush"];
            button.FontWeight = FontWeights.Normal;
        }

        if (selected is null)
            return;

        selected.Background = (Brush)Application.Current.Resources["PrimaryLightBrush"];
        selected.Foreground = (Brush)Application.Current.Resources["PrimaryDarkBrush"];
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
                _typing.BeginLanguageTransition(e.Version);
                try
                {
                    if (_audio.PlayProfile(profile, "language-change", e.DetectedAt))
                        _log.Info($"درخواست صدای تغییر زبان {profile.DisplayName} برای 0x{e.Hkl:X8} ثبت شد.");
                    else
                        _log.Warning($"پخش صدای تغییر زبان {profile.DisplayName} برای 0x{e.Hkl:X8} ممکن نشد.");
                }
                finally
                {
                    _typing.EndLanguageTransition(e.Version);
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
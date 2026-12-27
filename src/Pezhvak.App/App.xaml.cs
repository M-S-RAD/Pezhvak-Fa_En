using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using Application = System.Windows.Application;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;

namespace Pezhvak.App;

public partial class App : Application
{
    private SettingsService _settingsService = null!;
    private AppSettings _settings = null!;
    private SoundLibrary _sounds = null!;
    private AudioEngine _audio = null!;
    private KeyboardLayoutService _layouts = null!;
    private TypingDetectionService _typing = null!;

    private MainWindow? _window;
    private NotifyIcon? _tray;
    private Icon? _trayIcon;
    private ToolStripMenuItem? _trayLanguageToggle;
    private ToolStripMenuItem? _trayTypingToggle;
    private bool _exiting;
    private bool _balloonShown;
    private Mutex? _instanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // One running instance only. A second launch brings the existing window
        // to the front instead of loading a second audio engine and writing duplicates.
        _instanceMutex = new Mutex(initiallyOwned: true, @"Local\Pezhvak.SingleInstance", out bool isNewInstance);
        if (!isNewInstance)
        {
            BringExistingToFront();
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                _settingsService.Log.Error("Unhandled UI exception: " + args.Exception);
            }
            catch
            {
                // Logging must not throw.
            }

            if (_window is not null && !_exiting)
            {
                try
                {
                    _window.ShowToast("خطای غیرمنتظره رخ داد؛ جزئیات در لاگ ثبت شد.", true);
                }
                catch
                {
                    // Ignore UI errors during shutdown.
                }
            }

            args.Handled = true;
        };

        string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pezhvak");
        Directory.CreateDirectory(root);

        _settingsService = new SettingsService(root, new AppLog(Path.Combine(root, "Logs")));
        _settings = _settingsService.Load();
        LanguageProfileCatalog.Initialize(_settings);
        _settingsService.Save(_settings);

        if (!_settings.LayoutsInitialized)
        {
            _settings.LayoutsInitialized = true;
            _settingsService.Save(_settings);
        }

        _sounds = new SoundLibrary();
        if (!_sounds.LoadDefaults(AppContext.BaseDirectory))
            _settingsService.Log.Warning("One or both default sounds could not be loaded.");

        LoadCustomSounds();

        _audio = new AudioEngine(_sounds, message => _settingsService.Log.Info(message));
        // Either independent detector can require background audio. Turning off
        // language detection must not mute typing detection (and vice versa).
        _audio.SetEnabled(_settings.BackgroundAudioEnabled);
        _audio.SetVolume(_settings.AudioVolumePercent);

        _layouts = new KeyboardLayoutService(_settings.CheckIntervalMs);
        _layouts.Start();

        _typing = new TypingDetectionService(
            () => _layouts.CurrentHkl(),
            () => _layouts.CommittedHkl,
            () => _layouts.Version,
            hkl => LayoutResolver.Resolve(hkl, _settings.LanguageProfiles),
            () => _settings.TypingDetectionEnabled,
            profile => _audio.PlayProfile(profile, "typing"),
            message => _settingsService.Log.Info(message),
            currentSnapshot: () => _layouts.CurrentSnapshot(),
            currentFocusGeneration: () => _layouts.FocusGeneration);

        if (!_typing.SetEnabled(_settings.TypingDetectionEnabled))
        {
            _settings.TypingDetectionEnabled = false;
            _settingsService.Save(_settings);
            _audio.SetEnabled(_settings.BackgroundAudioEnabled);
        }

        _window = new MainWindow(_settings, _settingsService, _sounds, _audio, _layouts, _typing, _settingsService.Log, ExitApp);
        _window.AudioStateChanged += _ => UpdateTrayDetectionToggles();
        _window.DetectionStateChanged += UpdateTrayDetectionToggles;
        _window.Closing += OnWindowClosing;

        bool startHidden = _settings.StartInTray || _settings.StartMinimized;
        if (startHidden)
        {
            // Create the window (and its logic) but do not show it. The tray icon
            // is the only UI until the user opens Pezhvak from the tray or elsewhere.
            CreateTray();
        }
        else
        {
            _window.Show();
            CreateTray();

            if (e.Args.Any(arg => arg.Equals("--minimized", StringComparison.OrdinalIgnoreCase)))
            {
                _window.Hide();
                ShowTrayBalloon("پژواک در System Tray قرار گرفت.");
            }
        }
    }

    private void BringExistingToFront()
    {
        try
        {
            var current = Process.GetCurrentProcess();
            var existing = Process.GetProcessesByName("Pezhvak")
                .FirstOrDefault(p => p.Id != current.Id && p.MainWindowHandle != IntPtr.Zero);

            if (existing is null)
                return;

            ShowWindow(existing.MainWindowHandle, SW_RESTORE);
            SetForegroundWindow(existing.MainWindowHandle);
        }
        catch
        {
            // The second instance exits regardless; the user can use the tray icon.
        }
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private void LoadCustomSounds()
    {
        string soundsDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pezhvak",
            "Sounds");

        foreach (var profile in _settings.LanguageProfiles)
        {
            if (string.IsNullOrWhiteSpace(profile.CustomFile))
                continue;

            string path = Path.Combine(soundsDirectory, profile.CustomFile);
            if (!File.Exists(path))
            {
                _settingsService.Log.Warning($"Custom sound not found for {profile.DisplayName}: {profile.CustomFile}; using default.");
                continue;
            }

            if (!_sounds.TryLoadCustom(profile, path, out string saved))
                _settingsService.Log.Warning($"Custom sound failed to load for {profile.DisplayName}.");
            else
            {
                profile.CustomFile = saved;
                _settingsService.Log.Info($"Custom sound loaded for {profile.DisplayName}: {saved}.");
            }
        }
    }

    private void CreateTray()
    {
        _trayIcon = AppIcon.LoadTrayIcon();
        _tray = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "پژواک | Pezhvak",
            Visible = true
        };

        var menu = new ContextMenuStrip();

        var open = new ToolStripMenuItem("بازکردن پژواک");
        open.Click += (_, _) => _window?.ShowWindow();

        _trayLanguageToggle = new ToolStripMenuItem("تشخیص تغییر زبان")
        {
            Checked = _settings.LanguageDetectionEnabled,
            CheckOnClick = false
        };
        _trayLanguageToggle.Click += (_, _) =>
        {
            if (_window is null)
                return;

            _window.SetLanguageDetectionEnabled(!_window.Settings.LanguageDetectionEnabled);
            UpdateTrayDetectionToggles();
        };

        _trayTypingToggle = new ToolStripMenuItem("تشخیص هنگام تایپ")
        {
            Checked = _settings.TypingDetectionEnabled,
            CheckOnClick = false
        };
        _trayTypingToggle.Click += (_, _) =>
        {
            if (_window is null)
                return;

            bool next = !_window.Settings.TypingDetectionEnabled;
            if (!_window.SetTypingDetectionEnabled(next))
                _window.ShowToast("فعال‌سازی تشخیص تایپ ممکن نشد.", true);
            UpdateTrayDetectionToggles();
        };

        var exit = new ToolStripMenuItem("خروج");
        exit.Click += (_, _) => ExitApp();

        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_trayLanguageToggle);
        menu.Items.Add(_trayTypingToggle);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);

        _tray.ContextMenuStrip = menu;
        _tray.DoubleClick += (_, _) => _window?.ShowWindow();
        _tray.Visible = true;
        UpdateTrayDetectionToggles();
    }

    private void UpdateTrayDetectionToggles()
    {
        if (_window is null)
            return;

        if (_trayLanguageToggle is not null)
            _trayLanguageToggle.Checked = _window.Settings.LanguageDetectionEnabled;

        if (_trayTypingToggle is not null)
            _trayTypingToggle.Checked = _window.Settings.TypingDetectionEnabled;
    }

    private void ShowTrayBalloon(string message)
    {
        if (_balloonShown || _tray is null)
            return;

        _balloonShown = true;
        _tray.ShowBalloonTip(2500, "پژواک", message, ToolTipIcon.Info);
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_exiting)
            return;

        if (_settings.CloseWindowToTray)
        {
            e.Cancel = true;
            _window?.Hide();
            _settingsService.Log.Info("Window closed by user; kept running in the system tray.");
            ShowTrayBalloon("پژواک در System Tray باقی ماند.");
        }
        else
        {
            ExitApp();
        }
    }

    private void ExitApp()
    {
        if (_exiting)
            return;

        _exiting = true;

        _settingsService.Log.Info("Shutting down; audio, layout timer and tray are disposed.");

        try
        {
            _settingsService.Save(_settings);
        }
        catch
        {
            // Best effort on exit.
        }

        _audio.Dispose();
        _typing.Dispose();
        _layouts.Dispose();

        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }

        _trayIcon?.Dispose();
        _trayIcon = null;
        Shutdown();
    }
}

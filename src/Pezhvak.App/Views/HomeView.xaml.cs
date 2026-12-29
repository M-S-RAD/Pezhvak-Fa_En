using System.Windows;
using System.Windows.Input;
using Application = System.Windows.Application;
using System.Windows.Controls;
using Pezhvak.Core.Models;
using UserControl = System.Windows.Controls.UserControl;
using RoutedEventArgs = System.Windows.RoutedEventArgs;

namespace Pezhvak.App.Views;

public partial class HomeView : UserControl
{
    private readonly IAppHost _host;
    private uint _hkl;
    private string _name = "—";
    private LanguageProfile? _profile;
    private DateTime? _changedAt;
    private bool _syncingLanguage;
    private bool _syncingTyping;

    public HomeView(IAppHost host)
    {
        _host = host;
        InitializeComponent();

        ShowShortcut();
        PreviewButton.Click += OnPreviewClick;
        LanguageToggle.Checked += OnLanguageChanged;
        LanguageToggle.Unchecked += OnLanguageChanged;
        TypingToggle.Checked += OnTypingChanged;
        TypingToggle.Unchecked += OnTypingChanged;
        Refresh();
    }

    private bool _capturing;
    internal bool Capturing => _capturing && ShortcutButton.IsKeyboardFocused;
    private static CorrectionController Controller => ((App)Application.Current).Correction;

    private void ShowShortcut()
    {
        _capturing = false;
        ShortcutButton.Content = Controller.Registered ?? _host.Settings.CorrectionShortcut;
        Demo.SetShortcut(Controller.Registered);
        ShortcutHint.Text = Controller.Registered is null
            ? "میان‌بر در دسترس نیست؛ ترکیب دیگری انتخاب کنید."
            : "برای تغییر میان‌بر، روی دکمهٔ آن بزنید.";
    }

    private void CaptureShortcut(object sender, RoutedEventArgs e)
    {
        ShortcutButton.Focus();
        _capturing = true;
        ShortcutButton.Content = "کلیدها را فشار دهید…";
        ShortcutHint.Text = "Ctrl، Alt یا Win همراه حرف، عدد، Space یا کلید تابعی · لغو با Esc";
    }

    private void EndCapture(object sender, KeyboardFocusChangedEventArgs e) => ShowShortcut();
    private void DefaultShortcut(object sender, RoutedEventArgs e) => ApplyShortcut(AppSettings.DefaultShortcut);

    private void ShortcutKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_capturing) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { ShowShortcut(); return; }
        if (CorrectionController.Capture(key, Keyboard.Modifiers) is string value) ApplyShortcut(value);
    }

    private void ApplyShortcut(string value)
    {
        if (_host.Settings.ShortcutSounds.Any(s => s.Enabled && s.Shortcut == value) || !Controller.Bind(value))
        {
            ShowShortcut();
            ShortcutHint.Text = "این ترکیب رزرو شده یا در حال استفاده است. میان‌بر قبلی تغییر نکرد.";
            return;
        }
        _host.Settings.CorrectionShortcut = value;
        _host.SaveSettings();
        ShowShortcut();
        _host.ShowToast("میان‌بر اصلاح ذخیره شد.");
    }

    public void Update(uint hkl, string name, LanguageProfile? profile, DateTime? changedAt)
    {
        _hkl = hkl;
        _name = name;
        _profile = profile;
        _changedAt = changedAt;
        Refresh();
    }

    public void Refresh()
    {
        bool languageEnabled = _host.Settings.LanguageDetectionEnabled;
        bool typingEnabled = _host.Settings.TypingDetectionEnabled;

        _syncingLanguage = true;
        _syncingTyping = true;
        LanguageToggle.IsChecked = languageEnabled;
        TypingToggle.IsChecked = typingEnabled;
        _syncingLanguage = false;
        _syncingTyping = false;

        bool anyEnabled = languageEnabled || typingEnabled;
        StatusPill.Text = anyEnabled ? "فعال" : "غیرفعال";
        Dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, anyEnabled ? "SuccessBrush" : "TrackBrush");
        StatusDetail.Text = (languageEnabled, typingEnabled) switch
        {
            (true, true) => "تشخیص تغییر زبان و شروع تایپ روشن است.",
            (true, false) => "تشخیص تغییر زبان روشن است.",
            (false, true) => "تشخیص شروع تایپ روشن است.",
            _ => "هر دو تشخیص خاموش‌اند؛ اصلاح متن همچنان مستقل است."
        };
        CurrentLanguageText.Text = _hkl == 0 ? "زبان فعلی: نامشخص" : $"زبان فعلی: {_name}";
        CurrentLanguageText.ToolTip = _hkl == 0 ? null : $"0x{_hkl:X8}";
        string sound = _profile is null ? "بدون صدا" : $"صدای {_profile.DisplayName}";
        string last = _changedAt is DateTime t ? $"آخرین تغییر: {t:HH:mm:ss}" : "هنوز تغییری ثبت نشده";
        LastChangeText.Text = $"{sound}   ·   {last}";

        PreviewButton.IsEnabled = _hkl != 0 && _profile is not null;
    }

    private void OnLanguageChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncingLanguage)
            return;

        _host.SetLanguageDetectionEnabled(LanguageToggle.IsChecked == true);
    }

    private void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null)
        {
            _host.ShowToast("برای این چیدمان صدا تعریف نشده است.", true);
            return;
        }

        _host.Audio.PlayProfilePreview(_profile);
    }

    private void OnTypingChanged(object? sender, RoutedEventArgs e)
    {
        if (_syncingTyping)
            return;

        bool enabled = TypingToggle.IsChecked == true;
        if (!_host.SetTypingDetectionEnabled(enabled))
        {
            _syncingTyping = true;
            TypingToggle.IsChecked = !enabled;
            _syncingTyping = false;
            _host.ShowToast("فعال‌سازی تشخیص تایپ ممکن نشد.", true);
        }
    }
}
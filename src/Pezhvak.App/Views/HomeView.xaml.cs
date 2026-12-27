using System.Windows;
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

        PreviewButton.Click += OnPreviewClick;
        LanguageToggle.Checked += OnLanguageChanged;
        LanguageToggle.Unchecked += OnLanguageChanged;
        TypingToggle.Checked += OnTypingChanged;
        TypingToggle.Unchecked += OnTypingChanged;
        Refresh();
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
        StatusTitle.Text = anyEnabled ? "فعال" : "غیرفعال";

        string detectionText = languageEnabled && typingEnabled
            ? "هر دو تشخیص تغییر زبان و تایپ فعال هستند."
            : languageEnabled
                ? "فقط تشخیص تغییر زبان فعال است."
                : typingEnabled
                    ? "فقط تشخیص هنگام تایپ فعال است."
                    : "هر دو تشخیص تغییر زبان و تایپ خاموش هستند.";

        if (_hkl == 0)
        {
            CurrentLanguageText.Text = "زبان فعلی: مشخص نیست (پنجره‌ای فعال نیست).";
            StatusDetail.Text = detectionText + " زبان فعال به‌محض اینکه پنجره‌ای فعال شود نمایش داده می‌شود.";
        }
        else
        {
            CurrentLanguageText.Text = $"زبان فعلی: {_name}  ·  0x{_hkl:X8}";
            string targetText = _profile?.DisplayName ?? "بدون صدا";
            StatusDetail.Text = _profile is null
                ? detectionText + " این چیدمان برای صدا تعریف نشده است؛ برای جلوگیری از صدای اشتباه هیچ صدایی پخش نمی‌شود."
                : detectionText + $" صدای {targetText} برای تغییر زبان و شروع تایپ در دسترس است.";
        }

        LastChangeText.Text = _changedAt is DateTime t
            ? $"آخرین تغییر: {t:yyyy-MM-dd HH:mm:ss}"
            : "آخرین تغییر: ثبت نشده (شروع برنامه)";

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

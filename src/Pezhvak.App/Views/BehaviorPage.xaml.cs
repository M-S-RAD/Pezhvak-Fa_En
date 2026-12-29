using System.Windows;
using System.Windows.Input;
using Pezhvak.Core.Models;
using System.Windows.Controls;
using System.Windows.Media;
using Application = System.Windows.Application;
using Pezhvak.App;
using Pezhvak.Core.Services;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;
using RoutedEventArgs = System.Windows.RoutedEventArgs;

namespace Pezhvak.App.Views;

public partial class BehaviorPage : UserControl
{
    private readonly IAppHost _host;
    private bool _syncing;

    public BehaviorPage(IAppHost host)
    {
        _host = host;
        InitializeComponent();

        StartLoginCheck.Checked += OnStartLoginChanged;
        StartLoginCheck.Unchecked += OnStartLoginChanged;
        StartTrayCheck.Checked += OnSimpleSettingChanged;
        StartTrayCheck.Unchecked += OnSimpleSettingChanged;
        CloseToTrayCheck.Checked += OnSimpleSettingChanged;
        CloseToTrayCheck.Unchecked += OnSimpleSettingChanged;

        Loaded += (_, _) => Sync();
    }

    public void Sync()
    {
        _syncing = true;
        StartLoginCheck.IsChecked = _host.Settings.StartOnLogin;
        StartTrayCheck.IsChecked = _host.Settings.StartInTray;
        CloseToTrayCheck.IsChecked = _host.Settings.CloseWindowToTray;
        _syncing = false;
        UpdateLoginStatus();
    }

    private void OnStartLoginChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing)
            return;

        bool enabled = StartLoginCheck.IsChecked == true;
        _host.Settings.StartOnLogin = enabled;

        try
        {
            if (enabled)
                StartupManager.Enable();
            else
                StartupManager.Disable();

            _host.SaveSettings();
            UpdateLoginStatus();
            _host.ShowToast(enabled ? "میانبر ورود به ویندوز ساخته شد." : "میانبر ورود به ویندوز حذف شد.");
        }
        catch (Exception ex)
        {
            _host.Settings.StartOnLogin = false;
            StartLoginCheck.IsChecked = false;
            _host.SaveSettings();
            _host.ShowToast("ساخت میان‌بر ورود ممکن نشد: " + ex.Message, true);
        }
    }

    private void OnSimpleSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_syncing)
            return;

        bool startTray = StartTrayCheck.IsChecked == true;
        _host.Settings.StartInTray = startTray;
        _host.Settings.StartMinimized = startTray;
        _host.Settings.CloseWindowToTray = CloseToTrayCheck.IsChecked == true;
        _host.SaveSettings();
    }

    private void UpdateLoginStatus()
    {
        LoginStatus.Text = _host.Settings.StartOnLogin
            ? StartupManager.IsEnabled()
                ? "میانبر در پوشهٔ Startup سیستم ساخته شده است."
                : "در ورود به ویندوز اجرا می‌شود (میانبر در حال ساخت/به‌روزرسانی)."
            : "در ورود به ویندوز اجرا نمی‌شود.";
        LoginStatus.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
    }
}
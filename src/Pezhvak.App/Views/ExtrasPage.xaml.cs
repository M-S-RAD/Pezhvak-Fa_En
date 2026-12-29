using System.Windows;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;
using UserControl = System.Windows.Controls.UserControl;

namespace Pezhvak.App.Views;

public partial class ExtrasPage : UserControl
{
    private readonly MainWindow _host;
    internal bool Capturing => IsVisible && Rows.Children.OfType<ShortcutRow>().Any(r => r.Capturing);
    public ExtrasPage(MainWindow host)
    {
        InitializeComponent();
        _host = host;
        foreach (var item in host.Settings.ShortcutSounds) Insert(item);
        IsVisibleChanged += (_, _) => { if (!IsVisible) Manual.Clear(); };
    }

    private ShortcutRow Insert(ShortcutSound item)
    {
        var row = new ShortcutRow(_host, item);
        row.Remove += () =>
        {
            _host.Settings.ShortcutSounds.Remove(item);
            _host.ApplyCues();
            _host.SaveSettings();
            _host.Sounds.ClearCustom(item.Sound);
            Rows.Children.Remove(row);
        };
        Rows.Children.Add(row);
        return row;
    }

    private void AddRow(object sender, RoutedEventArgs e)
    {
        var item = new ShortcutSound();
        _host.Settings.ShortcutSounds.Add(item);
        _host.SaveSettings();
        var row = Insert(item);
        row.UpdateLayout();
        row.BringIntoView();
        row.StartCapture();
    }

    private void ClearManual(object sender, RoutedEventArgs e) => Manual.Clear();
    private void ConvertManual(object sender, RoutedEventArgs e)
    {
        var layouts = LayoutCatalog.DiscoverAll();
        uint? target = null;
        if (layouts.Count > 2)
        {
            var picker = new LayoutPicker(layouts) { Owner = _host };
            if (picker.ShowDialog() != true) return;
            target = picker.Target;
        }
        var plan = LayoutCorrection.Plan(Manual.Text, true, _host.Layouts.CurrentHkl(), layouts.Select(x => x.Hkl).ToArray(), target);
        if (plan == null) { _host.ShowToast("متن با چیدمان‌های فعال قابل تبدیل نیست.", true); return; }
        Manual.Text = plan.Text;
        Manual.Focus();
        Manual.SelectAll();
        if (_host.Settings.CorrectionSound.HasSound) _host.Audio.PlayCorrection(_host.Settings.CorrectionSound);
    }
}

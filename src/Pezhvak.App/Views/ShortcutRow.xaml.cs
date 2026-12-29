using System.Windows;
using System.Windows.Input;
using Pezhvak.Core.Models;
using UserControl = System.Windows.Controls.UserControl;

namespace Pezhvak.App.Views;

public partial class ShortcutRow : UserControl
{
    private readonly MainWindow _host;
    private readonly ShortcutSound _item;
    private readonly SoundEditor _editor;
    private bool _capturing, _sync;
    internal bool Capturing => _capturing && BindingButton.IsKeyboardFocused;
    internal event Action? Remove;

    public ShortcutRow(MainWindow host, ShortcutSound item)
    {
        InitializeComponent();
        _host = host;
        _item = item;
        ActionName.Text = item.Name;
        ActionName.TextChanged += (_, _) => item.Name = ActionName.Text;
        ActionName.LostKeyboardFocus += (_, _) => host.SaveSettings();
        _editor = new SoundEditor(host, item.Sound);
        BindingButton.LostKeyboardFocus += (_, _) => Refresh();
        EnabledSwitch.Checked += Toggle;
        EnabledSwitch.Unchecked += Toggle;
        Refresh();
    }

    private void Refresh()
    {
        _capturing = false;
        _sync = true;
        EnabledSwitch.IsChecked = _item.Enabled;
        EnabledSwitch.ToolTip = _item.Enabled ? "روشن" : "خاموش";
        ActionName.Opacity = BindingButton.Opacity = ChooseSound.Opacity = Preview.Opacity = _item.Enabled ? 1 : 0.86;
        string sound = !string.IsNullOrWhiteSpace(_item.Sound.CustomFile) ? "شخصی"
            : _item.Sound.DefaultSoundId is SoundId id ? SoundCatalog.DisplayName(id) : "بدون صدا";
        // The library's explanatory suffix stays available in the tooltip and picker.
        SoundName.Text = sound.Split('·', 2)[0].TrimEnd();
        ChooseSound.ToolTip = "انتخاب صدا: " + sound;
        BindingButton.Content = string.IsNullOrEmpty(_item.Shortcut) ? "انتخاب میان‌بر" : _item.Shortcut;
        _sync = false;
    }

    private void Play(object sender, RoutedEventArgs e) => _editor.Preview();

    private void Choose(object sender, RoutedEventArgs e)
    {
        _editor.Refresh();
        var dialog = new Window
        {
            Owner = _host, ShowInTaskbar = false, Title = "انتخاب صدا · " + _item.Shortcut,
            FlowDirection = System.Windows.FlowDirection.LeftToRight, Width = 540,
            FontFamily = _host.FontFamily, FontSize = _host.FontSize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.Height,
            Content = _editor
        };
        _editor.FlowDirection = System.Windows.FlowDirection.RightToLeft;
        dialog.SetResourceReference(BackgroundProperty, "CardBrush");
        dialog.PreviewKeyDown += (_, key) =>
        {
            if (key.Key == Key.Escape && !_editor.DefaultSoundComboBox.IsDropDownOpen) dialog.Close();
        };
        try { dialog.ShowDialog(); }
        finally { dialog.Content = null; Refresh(); }
    }

    private void Toggle(object sender, RoutedEventArgs e)
    {
        if (_sync) return;
        bool next = EnabledSwitch.IsChecked == true;
        if (next && !Available(_item.Shortcut)) { Refresh(); return; }
        bool old = _item.Enabled;
        _item.Enabled = next;
        if (!_host.ApplyCues()) { _item.Enabled = old; _host.ShowToast("فعال‌سازی ممکن نشد.", true); }
        _host.SaveSettings();
        Refresh();
    }

    private bool Available(string value)
    {
        if (!CorrectionController.Parse(value, out _, out _))
            _host.ShowToast("ابتدا میان‌بر را انتخاب کنید.", true);
        else if (value == _host.Settings.CorrectionShortcut || _host.Settings.ShortcutSounds.Any(x => x != _item && x.Shortcut == value))
            _host.ShowToast("این ترکیب قبلاً انتخاب شده است.", true);
        else return true;
        return false;
    }

    private void DeleteClick(object sender, RoutedEventArgs e) => Remove?.Invoke();
    private void Capture(object sender, RoutedEventArgs e) => StartCapture();
    internal void StartCapture()
    {
        BindingButton.Focus();
        BindingButton.Opacity = 1;
        BindingButton.Content = "کلیدها را بزنید…";
        _capturing = true;
    }

    private void KeyPressed(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_capturing) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) Refresh();
        else if (CorrectionController.Capture(key, Keyboard.Modifiers) is string value) Assign(value);
    }

    private void Assign(string value)
    {
        if (Available(value))
        {
            _item.Shortcut = value;
            _host.ApplyCues();
            _host.SaveSettings();
        }
        Refresh();
    }
}
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Application = System.Windows.Application;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;
using Brush = System.Windows.Media.Brush;
using ComboBox = System.Windows.Controls.ComboBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;
using RoutedEventArgs = System.Windows.RoutedEventArgs;

namespace Pezhvak.App.Views;

public partial class SoundEditor : UserControl
{
    private readonly IAppHost _host;
    private readonly LanguageProfile _profile;
    private bool _syncingCombo;

    public SoundEditor(IAppHost host, LanguageProfile profile)
    {
        _host = host;
        _profile = profile;
        InitializeComponent();

        bool cue = host.Settings.ShortcutSounds.Any(x => x.Sound == profile);
        if (cue)
        {
            Frame.Margin = new Thickness(0);
            Frame.BorderThickness = new Thickness(0);
            Options.IsExpanded = true;
            Options.Template = (ControlTemplate)FindResource("CueDetails");
        }
        TitleText.Text = cue ? "انتخاب صدا" : profile.DisplayName;
        DescriptionText.Text = cue ? "از فهرست انتخاب کنید یا فایل صوتی دلخواهتان را باز کنید." : profile == host.Settings.CorrectionSound
            ? "فقط بعد از تأیید جایگزینی متن پخش می‌شود. می‌توانید فایل شخصی انتخاب کنید یا صدا را ببندید."
            : $"صدایی که هنگام تغییر به {profile.DisplayName} پخش می‌شود. WAV، MP3، WMA، M4A/AAC، AIFF و فرمت‌های پشتیبانی‌شدهٔ Windows Media Foundation پذیرفته می‌شوند.";
        DefaultSoundComboBox.SelectionChanged += OnDefaultSoundChanged;
        Refresh();
    }

    public void Refresh()
    {
        UpdateCombo();

        bool custom = _host.Sounds.HasCustom(_profile);
        LoadedSound? resolved = _host.Sounds.ResolveProfile(_profile);
        string? error = _host.Sounds.GetProfileError(_profile);

        if (custom)
        {
            SourceText.Text = "منبع: فایل شخصی";
            FileText.Text = resolved?.DisplayName ?? _profile.CustomFile ?? "—";
            StatusText.Text = "آمادهٔ پخش";
            StatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessBrush");
            HeaderStatus.Text = "شخصی";
            HeaderStatus.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessBrush");
        }
        else if (resolved is not null)
        {
            SourceText.Text = "منبع: صدای پیش‌فرض";
            FileText.Text = resolved.DisplayName;
            StatusText.Text = error ?? "آمادهٔ پخش";
            StatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, error is null ? "SuccessBrush" : "DangerBrush");
            HeaderStatus.Text = _profile.DefaultSoundId is SoundId sound ? SoundCatalog.DisplayName(sound) : "پیش‌فرض";
            HeaderStatus.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "MutedBrush");
        }
        else
        {
            SourceText.Text = "منبع: بدون صدا";
            FileText.Text = "—";
            StatusText.Text = error ?? "برای این گزینه صدایی انتخاب نشده است.";
            StatusText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "DangerBrush");
            HeaderStatus.Text = "بدون صدا";
            HeaderStatus.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "DangerBrush");
        }
    }

    private void UpdateCombo()
    {
        _syncingCombo = true;
        DefaultSoundComboBox.Items.Clear();

        DefaultSoundComboBox.Items.Add(new ComboBoxItem
        {
            Content = "بدون صدا",
            Tag = null
        });

        foreach (SoundId id in _host.Sounds.DefaultSoundIds)
        {
            DefaultSoundComboBox.Items.Add(new ComboBoxItem
            {
                Content = SoundCatalog.DisplayName(id),
                Tag = id
            });
        }

        DefaultSoundComboBox.SelectedItem = DefaultSoundComboBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(i => i.Tag is SoundId id && id == _profile.DefaultSoundId)
            ?? DefaultSoundComboBox.Items[0];

        _syncingCombo = false;
    }

    private void OnDefaultSoundChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingCombo)
            return;

        if (sender is ComboBox combo && combo.SelectedItem is ComboBoxItem item)
        {
            if ((_profile == _host.Settings.CorrectionSound || _host.Settings.ShortcutSounds.Any(x => x.Sound == _profile)) && _profile.CustomFile is not null)
                _host.Sounds.ClearCustom(_profile);
            _profile.DefaultSoundId = item.Tag is SoundId id ? id : null;
            _host.SaveSettings();
            _host.RefreshHome();
            Refresh();
        }
    }

    private void OnPickClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = $"انتخاب صدای شخصی برای {_profile.DisplayName}",
            Filter = "فایل‌های صوتی|*.wav;*.wave;*.mp3;*.mp2;*.wma;*.m4a;*.m4b;*.mp4;*.aac;*.aif;*.aiff;*.flac;*.ogg;*.opus|WAV|*.wav;*.wave|MP3|*.mp3;*.mp2|Windows Media|*.wma|M4A/AAC|*.m4a;*.m4b;*.mp4;*.aac|AIFF|*.aif;*.aiff|همهٔ فایل‌ها|*.*",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog() != true)
            return;

        if (!_host.Sounds.TryLoadCustom(_profile, dialog.FileName, out string saved))
        {
            _host.ShowToast(_host.Sounds.GetProfileError(_profile) ?? "فایل صوتی معتبر نیست.", true);
            Refresh();
            return;
        }

        _profile.CustomFile = saved;
        _host.SaveSettings();
        _host.RefreshHome();
        Refresh();
        _host.ShowToast($"صدای شخصی «{Path.GetFileName(dialog.FileName)}» برای {_profile.DisplayName} انتخاب شد.");
    }

    private void OnPlayClick(object sender, RoutedEventArgs e) => Preview();

    internal void Preview()
    {
        if (_host.Sounds.ResolveProfile(_profile) is null)
        {
            _host.ShowToast("برای این گزینه صدایی در دسترس نیست.", true);
            return;
        }

        _host.Audio.PlayProfilePreview(_profile);
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        _host.Sounds.ClearCustom(_profile);
        _host.SaveSettings();
        _host.RefreshHome();
        Refresh();
        _host.ShowToast("صدای شخصی برداشته و صدای پیش‌فرض استفاده شد.");
    }
}